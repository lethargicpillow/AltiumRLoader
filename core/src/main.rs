#[cfg(not(windows))]
fn main() {
    eprintln!("The live credential probe requires Windows.");
    std::process::exit(1);
}

#[cfg(windows)]
mod probe {
    use altiumrloader_core::{samacsys::{Credentials, Provider}, vault};
    use std::{error::Error, io::{self, Write}, path::Path};

    const USAGE: &str = "Usage:\n  login [--remember]\n  search KEYWORDS [--exact] [--session]\n  fetch PART_ID NEW_DIRECTORY [--step] [--altium-symbols] [--session]\n  logout";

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
