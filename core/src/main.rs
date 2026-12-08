#[cfg(not(windows))]
fn main() {
    eprintln!("The live credential probe requires Windows.");
    std::process::exit(1);
}

#[cfg(windows)]
mod probe {
    use altiumrloader_core::{samacsys::{Credentials, Provider}, vault, catalog, easyeda, snapmagic};
    use std::{error::Error, io::{self, Read, Write}, path::Path};

    const USAGE: &str = "Usage:\n  login [--remember]\n  samacsys-login-stdin\n  samacsys-account-status\n  samacsys-account-check\n  network-check\n  search KEYWORDS [--exact] [--session]\n  fetch PART_ID NEW_DIRECTORY [--step] [--altium-symbols] [--session]\n  catalog-search SOURCES KEYWORDS\n  samacsys-diagnose-search KEYWORDS\n  samacsys-import PART_ID NEW_DIRECTORY\n  catalog-preview SOURCE ID MPN MANUFACTURER [IMAGE_3D_URL]\n  easyeda-fetch LCSC_ID NEW_DIRECTORY\n  snapmagic-fetch UNIPART_ID NEW_DIRECTORY\n  logout";

    fn prompt() -> Result<Credentials, Box<dyn Error>> {
        print!("SamacSys email: ");
        io::stdout().flush()?;
        let mut email = String::new();
        io::stdin().read_line(&mut email)?;
        let password = rpassword::prompt_password("SamacSys password: ")?;
        Ok(Credentials::new(email.trim().to_owned(), password)?)
    }
    async fn credentials(p: &Provider, session: bool) -> Result<Credentials, Box<dyn Error>> {
        if !session {
            if let Some(saved) = vault::load()? { return Ok(saved); }
        }
        let c = prompt()?;
        p.login(&c).await?;
        Ok(c)
    }
    fn flags(args: &[String], allowed: &[&str]) -> bool {
        args.iter().all(|a| allowed.contains(&a.as_str()))
    }
    fn has(args: &[String], flag: &str) -> bool { args.iter().any(|a| a == flag) }

    pub async fn run() -> Result<(), Box<dyn Error>> {
        let args: Vec<String> = std::env::args().skip(1).collect();
        match args.first().map(String::as_str) {
            Some("catalog-preview") if args.len() == 5 || args.len() == 6 => {
                let images = altiumrloader_core::preview::get(&args[1],&args[2],&args[3],&args[4],args.get(5).map(String::as_str)).await;
                println!("{}",serde_json::to_string(&images)?);
            }
            Some("network-check") if args.len() == 1 => {
                altiumrloader_core::network::validate_settings()?;
                let p=Provider::new()?;
                let _image=p.preview("6648",altiumrloader_core::samacsys::Preview::Symbol).await?;
                println!("Connection OK");
            }
            Some("samacsys-account-status") if args.len() == 1 => {
                println!("{}",serde_json::json!({"saved":vault::load()?.is_some()}));
            }
            Some("samacsys-account-check") if args.len() == 1 => {
                use altiumrloader_core::samacsys::Error as AuthError;
                let state=match vault::load(){
                    Err(_)=>"vault_unavailable",
                    Ok(None)=>"not_configured",
                    Ok(Some(c))=>match Provider::new(){
                        Err(_)=>"connection_failed",
                        Ok(p)=>match p.login(&c).await{
                            Ok(())=>"authenticated",
                            Err(AuthError::Unauthorized)=>"rejected",
                            Err(_)=>"connection_failed",
                        }
                    }
                };
                // Fixed status vocabulary; no account, password, URL,
                // response body or provider exception is exposed.
                println!("{}",serde_json::json!({"state":state}));
            }
            Some("samacsys-login-stdin") if args.len() == 1 => {
                // A bounded private stdin pipe; no credential in arguments,
                // environment, files or diagnostic output.
                #[derive(serde::Deserialize)]
                #[serde(deny_unknown_fields)]
                struct Login { email:String, password:String }
                let mut raw=zeroize::Zeroizing::new(Vec::new());
                io::stdin().lock().take(16385).read_to_end(&mut *raw)?;
                if raw.len()>16384 {return Err("invalid login input".into());}
                let login:Login=serde_json::from_slice(&raw).map_err(|_|"invalid login input")?;
                let c=Credentials::new(login.email.trim().to_owned(),login.password)?;
                drop(raw);
                Provider::new()?.login(&c).await?;
                vault::save(&c)?;
                println!("Login OK");
            }
            Some("samacsys-diagnose-search") if args.len() == 2 => {
                let p = Provider::new()?;
                let c = vault::load()?.ok_or("SamacSys login required; run login --remember")?;
                let report = p.diagnose_search(&c, &args[1]).await?;
                println!("{}", serde_json::to_string_pretty(&report)?);
            }
            Some("samacsys-import") if args.len() == 3 => {
                // UI worker is strictly noninteractive. Never prompt for a
                // password when stdin belongs to the Altium host.
                let dir=Path::new(&args[2]);
                if dir.exists(){return Err("choose a new output directory".into());}
                let p=Provider::new()?;
                let c=vault::load()?.ok_or("SamacSys login required")?;
                let cb=p.cb(&c,&args[1],false).await?;
                let model=altiumrloader_core::cb::parse(&cb)?;
                let step=if model.footprint.step.is_some(){Some(p.step(&c,&args[1]).await?)}else{None};
                let json=serde_json::to_vec(&model)?;
                std::fs::create_dir(dir)?;
                let write=|name:&str,bytes:&[u8]|->io::Result<()>{
                    std::fs::OpenOptions::new().write(true).create_new(true).open(dir.join(name))?.write_all(bytes)
                };
                write("model.cb",&cb)?;
                if let Some(ref bytes)=step{write("model.step",bytes)?;}
                write("model.json",&json)?;
                println!("{}",serde_json::json!({"ok":true,"step":step.is_some()}));
            }
            Some("catalog-search") if args.len() == 3 => {
                let sources = catalog::selection(&args[1])?;
                let account = if sources.contains(&catalog::Source::SamacSys) {
                    match vault::load() {
                        Ok(account) => account,
                        Err(_) => { eprintln!("SamacSys credential vault unavailable"); None }
                    }
                } else { None };
                let groups = catalog::search(&sources, &args[2], account.as_ref()).await;
                println!("{}", serde_json::to_string_pretty(&groups)?);
                if groups.iter().all(|g| g.error.is_some()) { return Err("all selected providers failed".into()); }
            }
            Some("snapmagic-fetch") if args.len() == 3 => {
                let dir = Path::new(&args[2]);
                if dir.exists() { return Err("choose a new output directory".into()); }
                print!("SnapMagic email/username: ");
                io::stdout().flush()?;
                let mut username = String::new();
                io::stdin().read_line(&mut username)?;
                let password = zeroize::Zeroizing::new(rpassword::prompt_password("SnapMagic password: ")?);
                let p = snapmagic::Provider::new()?;
                let session = p.login(username.trim(),password.as_str()).await?;
                drop(password);
                eprintln!("Login response accepted; requesting native model.");
                let artifact = p.fetch_altium(&session,&args[1]).await?;
                std::fs::create_dir(dir)?;
                std::fs::OpenOptions::new().write(true).create_new(true)
                    .open(dir.join(artifact.filename))?.write_all(&artifact.bytes)?;
                println!("Downloaded {} ({} bytes); format signature only, not yet imported.", artifact.filename, artifact.bytes.len());
            }
            Some("easyeda-fetch") if args.len() == 3 => {
                let p = easyeda::Provider::new()?;
                let data = p.cad(&args[1]).await?;
                let dir = Path::new(&args[2]);
                std::fs::create_dir(dir)?;
                let mut file = std::fs::OpenOptions::new().write(true).create_new(true).open(dir.join("easyeda.json"))?;
                serde_json::to_writer_pretty(&mut file, &data)?;
                println!("Saved diagnostic CAD JSON; not converted or imported.");
            }
            Some("logout") if args.len() == 1 => {
                vault::delete()?;
                println!("Saved credential removed.");
            }
            Some("login") if flags(&args[1..], &["--remember"]) => {
                let provider = Provider::new()?;
                let c = prompt()?;
                provider.login(&c).await?;
                if has(&args[1..], "--remember") {
                    vault::save(&c)?;
                    println!("Login OK; credential saved in Windows Credential Manager.");
                } else {
                    println!("Login OK; no credential persisted by this invocation.");
                }
            }
            Some("search") if args.len() >= 2 && flags(&args[2..], &["--exact","--session"]) => {
                let p = Provider::new()?;
                let c = credentials(&p, has(&args[2..], "--session")).await?;
                let results = p.search(&c, &args[1], has(&args[2..], "--exact")).await?;
                println!("{}", serde_json::to_string_pretty(&results)?);
            }
            Some("fetch") if args.len() >= 3 && flags(&args[3..], &["--step","--altium-symbols","--session"]) => {
                let p = Provider::new()?;
                let c = credentials(&p, has(&args[3..], "--session")).await?;
                let cb = p.cb(&c, &args[1], has(&args[3..], "--altium-symbols")).await?;
                let step = if has(&args[3..], "--step") {
                    Some(p.step(&c, &args[1]).await?)
                } else { None };
                // User-selected new directory, fixed output names, no remote filenames.
                let dir = Path::new(&args[2]);
                std::fs::create_dir(dir)?;
                fn write(path: &Path, body: &[u8]) -> io::Result<()> {
                    std::fs::OpenOptions::new().write(true).create_new(true).open(path)?.write_all(body)
                }
                write(&dir.join("model.cb"), &cb)?;
                if let Some(bytes) = step { write(&dir.join("model.step"), &bytes)?; }
                println!("Downloaded diagnostic files; not converted or imported.");
            }
            _ => return Err(USAGE.into()),
        }
        Ok(())
    }
}
#[cfg(windows)]
#[tokio::main]
async fn main() {
    if let Err(e) = probe::run().await {
        eprintln!("{e}");
        std::process::exit(1);
    }
}
