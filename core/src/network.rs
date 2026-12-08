//! Per-user proxy policy. Never alter Windows global proxy settings.
use reqwest::{ClientBuilder, Proxy, Url};
use serde::Deserialize;
use std::sync::OnceLock;
#[cfg(windows)]
use std::io::Read;

#[derive(Debug, Clone, Copy, PartialEq, Eq, thiserror::Error)]
#[error("invalid or unreadable AltiumRLoader network settings")]
pub struct Error;
#[derive(Clone, Debug, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
struct Settings { mode: Mode, proxy: String }
#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Eq)]
#[serde(rename_all="lowercase")]
enum Mode { System, Direct, Manual }
impl Default for Settings {
    fn default()->Self { Self{mode:Mode::System,proxy:String::new()} }
}

fn manual_url(raw:&str)->Result<String,Error>{
    if raw.len()>512 || !raw.is_ascii(){return Err(Error);}
    let (scheme,authority)=raw.split_once("://").ok_or(Error)?;
    if !matches!(scheme,"http"|"socks5"){return Err(Error);}
    let (host,port)=authority.rsplit_once(':').ok_or(Error)?;
    if port.is_empty() || port.len()>5 || !port.bytes().all(|b|b.is_ascii_digit())
        || port.parse::<u16>().ok().filter(|n|*n>0).is_none(){return Err(Error);}
    if host.starts_with('[') && host.ends_with(']'){
        if host[1..host.len()-1].parse::<std::net::Ipv6Addr>().is_err(){return Err(Error);}
    }else if host.is_empty() || !host.bytes().all(|b|b.is_ascii_alphanumeric()||b==b'.'||b==b'-'){
        return Err(Error);
    }
    let url=Url::parse(raw).map_err(|_|Error)?;
    if url.host_str().is_none() || !url.username().is_empty() || url.password().is_some() ||
        !matches!(url.path(),""|"/") || url.query().is_some() || url.fragment().is_some(){return Err(Error);}
    // Chromium SOCKS5 resolves names at the proxy. Use socks5h in reqwest.
    Ok(format!("{}://{}",if scheme=="socks5"{"socks5h"}else{"http"},authority))
}
#[cfg(any(windows,test))]
fn parse(bytes:&[u8])->Result<Settings,Error>{
    if bytes.len()>4096{return Err(Error);}
    let s:Settings=serde_json::from_slice(bytes).map_err(|_|Error)?;
    match s.mode{
        Mode::Manual=>{manual_url(&s.proxy)?;}
        _ if !s.proxy.is_empty()=>return Err(Error),
        _=>{}
    }
    Ok(s)
}
fn load()->Result<Settings,Error>{
    #[cfg(windows)]
    {
        let root=std::env::var_os("LOCALAPPDATA").ok_or(Error)?;
        if root.is_empty(){return Err(Error);}
        let path=std::path::PathBuf::from(root).join("AltiumRLoader").join("network.json");
        let file=match std::fs::File::open(path){
            Ok(f)=>f,
            Err(e) if e.kind()==std::io::ErrorKind::NotFound=>return Ok(Settings::default()),
            Err(_)=>return Err(Error),
        };
        let mut bytes=Vec::new();
        file.take(4097).read_to_end(&mut bytes).map_err(|_|Error)?;
        parse(&bytes)
    }
    #[cfg(not(windows))]
    { Ok(Settings::default()) }
}
fn apply(builder:ClientBuilder,s:&Settings)->Result<ClientBuilder,Error>{
    match s.mode{
        // Static OS/environment proxy discovery, not full PAC/WPAD support.
        Mode::System=>Ok(builder),
        Mode::Direct=>Ok(builder.no_proxy()),
        Mode::Manual=>Ok(builder.no_proxy().proxy(Proxy::all(manual_url(&s.proxy)?).map_err(|_|Error)?)),
    }
}
pub fn configure(builder:ClientBuilder)->Result<ClientBuilder,Error>{
    static SETTINGS:OnceLock<Result<Settings,Error>>=OnceLock::new();
    apply(builder,SETTINGS.get_or_init(load).as_ref().map_err(|_|Error)?)
}
pub fn validate_settings()->Result<(),Error>{
    configure(reqwest::Client::builder())?.build().map(|_|()).map_err(|_|Error)
}
#[cfg(test)]
mod tests{
    use super::*;
    use std::{io::{Read,Write},net::TcpListener,time::Duration};
    #[test] fn strict_policy(){
        assert_eq!(parse(br#"{"mode":"system","proxy":""}"#).unwrap(),Settings::default());
        assert_eq!(manual_url("socks5://127.0.0.1:1080").unwrap(),"socks5h://127.0.0.1:1080");
        assert_eq!(manual_url("http://[::1]:8080").unwrap(),"http://[::1]:8080");
        for bad in ["http://user:pass@127.0.0.1:8080","http://127.0.0.1:0","http://127.0.0.1:65536","http://127.0.0.1","http://host:80/","http://host:80?x","http://host:80 --no-proxy-server","file://host:80","socks5h://host:1080","http://host:80\n"]{
            assert!(manual_url(bad).is_err(),"{bad}");
        }
        assert!(parse(br#"{"mode":"direct","proxy":"http://host:80"}"#).is_err());
        assert!(parse(br#"{"mode":"unknown","proxy":""}"#).is_err());
        assert!(parse(br#"{"mode":"manual","proxy":"http://host:80","password":"x"}"#).is_err());
    }
    fn listener()->TcpListener{
        let l=TcpListener::bind("127.0.0.1:0").unwrap();
        l.set_nonblocking(true).unwrap();l
    }
    fn accept(l:TcpListener)->std::net::TcpStream{
        let end=std::time::Instant::now()+Duration::from_secs(6);
        loop{
            match l.accept(){
                Ok((s,_))=>{s.set_nonblocking(false).unwrap();s.set_read_timeout(Some(Duration::from_secs(5))).unwrap();s.set_write_timeout(Some(Duration::from_secs(5))).unwrap();return s;}
                Err(e) if e.kind()==std::io::ErrorKind::WouldBlock && std::time::Instant::now()<end=>std::thread::sleep(Duration::from_millis(10)),
                Err(e)=>panic!("proxy not contacted: {e}"),
            }
        }
    }
    #[tokio::test] async fn http_proxy_connect(){
        let l=listener();let addr=l.local_addr().unwrap();
        let server=std::thread::spawn(move||{
            let mut s=accept(l);let mut data=Vec::new();let mut b=[0u8;1];
            while data.len()<4096 && !data.ends_with(b"\r\n\r\n"){s.read_exact(&mut b).unwrap();data.push(b[0]);}
            assert!(data.starts_with(b"CONNECT example.invalid:443 HTTP/1.1\r\n"));
            s.write_all(b"HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n").unwrap();
        });
        let client=apply(reqwest::Client::builder(),&Settings{mode:Mode::Manual,proxy:format!("http://{addr}")}).unwrap().timeout(Duration::from_secs(5)).build().unwrap();
        assert!(client.get("https://example.invalid/").send().await.is_err());
        server.join().unwrap();
    }
    #[tokio::test] async fn socks5_delegates_dns(){
        let l=listener();let addr=l.local_addr().unwrap();
        let server=std::thread::spawn(move||{
            let mut s=accept(l);
            let mut hello=[0u8;2];s.read_exact(&mut hello).unwrap();assert_eq!(hello[0],5);
            let mut methods=vec![0;hello[1] as usize];s.read_exact(&mut methods).unwrap();assert!(methods.contains(&0));
            s.write_all(&[5,0]).unwrap();
            let mut head=[0u8;5];s.read_exact(&mut head).unwrap();
            assert_eq!(&head[..4],&[5,1,0,3]);
            let mut name=vec![0;head[4] as usize];s.read_exact(&mut name).unwrap();assert_eq!(name,b"example.invalid");
            let mut port=[0;2];s.read_exact(&mut port).unwrap();assert_eq!(u16::from_be_bytes(port),443);
            s.write_all(&[5,5,0,1,0,0,0,0,0,0]).unwrap();
        });
        let client=apply(reqwest::Client::builder(),&Settings{mode:Mode::Manual,proxy:format!("socks5://{addr}")}).unwrap().timeout(Duration::from_secs(5)).build().unwrap();
        assert!(client.get("https://example.invalid/").send().await.is_err());
        server.join().unwrap();
    }
    #[tokio::test] async fn direct_connects_without_proxy(){
        let l=listener();let addr=l.local_addr().unwrap();
        let server=std::thread::spawn(move||{
            let mut s=accept(l);let mut data=Vec::new();let mut b=[0u8;1];
            while data.len()<4096 && !data.ends_with(b"\r\n\r\n"){s.read_exact(&mut b).unwrap();data.push(b[0]);}
            assert!(data.starts_with(b"GET /probe HTTP/1.1\r\n"));
            s.write_all(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK").unwrap();
        });
        let client=apply(reqwest::Client::builder(),&Settings{mode:Mode::Direct,proxy:String::new()}).unwrap().timeout(Duration::from_secs(5)).build().unwrap();
        assert_eq!(client.get(format!("http://{addr}/probe")).send().await.unwrap().text().await.unwrap(),"OK");
        server.join().unwrap();
    }
}
