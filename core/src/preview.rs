//! Public image previews. No account credentials or browser cookies.
use crate::samacsys;
use base64::{engine::general_purpose::STANDARD, Engine};
use reqwest::{Client, Url};
use serde::Serialize;
use std::time::Duration;
const LIMIT: usize = 2*1024*1024;
#[derive(Serialize)]
pub struct Tile { png: Option<String>, error: Option<&'static str> }
impl Tile {
    fn missing(error: &'static str) -> Self { Self {png:None,error:Some(error)} }
    fn image(bytes: Vec<u8>) -> Self {
        if !valid_png(&bytes) { return Self::missing("Invalid preview"); }
        Self {png:Some(STANDARD.encode(bytes)),error:None}
    }
}
fn valid_png(b: &[u8]) -> bool {
    if b.len()<33 || b.len()>LIMIT || !b.starts_with(b"\x89PNG\r\n\x1a\n")
        || &b[8..16]!=b"\x00\x00\x00\x0dIHDR" { return false; }
    let w=u32::from_be_bytes(b[16..20].try_into().unwrap());
    let h=u32::from_be_bytes(b[20..24].try_into().unwrap());
    (1..=4096).contains(&w) && (1..=4096).contains(&h) && u64::from(w)*u64::from(h)<=16_777_216
}
fn snap_url(mpn:&str,mfr:&str,kind:&str)->Option<Url> {
    for s in [mpn,mfr] {
        if s.trim().is_empty() || s.len()>320 || s=="." || s==".." ||
            s.chars().any(|c| c.is_control() || c=='/' || c=='\\') {return None;}
    }
    if !matches!(kind,"Symbol"|"Footprint"|"3Dmodel") {return None;}
    let mut url=Url::parse("https://snapeda.s3.amazonaws.com/").ok()?;
    url.path_segments_mut().ok()?.clear().push("partimage").push(mfr).push(&format!("{mpn}-{kind}.png"));
    Some(url)
}
async fn snap(client:&Client,mpn:&str,mfr:&str,kind:&str)->Tile {
    let Some(url)=snap_url(mpn,mfr,kind) else{return Tile::missing("Unavailable");};
    fetch_png(client,url).await
}
async fn fetch_png(client:&Client,url:Url)->Tile {
    let Ok(mut response)=client.get(url).send().await else{return Tile::missing("Unavailable");};
    if !response.status().is_success() || response.content_length().is_some_and(|n|n>LIMIT as u64) {
        return Tile::missing("Unavailable");
    }
    let mut bytes=Vec::new();
    loop {
        match response.chunk().await {
            Ok(Some(chunk)) if chunk.len()<=LIMIT.saturating_sub(bytes.len())=>bytes.extend_from_slice(&chunk),
            Ok(None)=>return Tile::image(bytes),
            _=>return Tile::missing("Unavailable"),
        }
    }
}
async fn sam(p:&samacsys::Provider,id:&str,kind:samacsys::Preview)->Tile {
    match p.preview(id,kind).await {
        Ok(b)=>Tile::image(b),
        Err(_)=>Tile::missing("Unavailable"),
    }
}
// Only public HTTPS image endpoints belonging to the provider. Legacy
// http links may be upgraded, but never fetched over cleartext HTTP.
// No provider credentials, redirects or arbitrary target origins. Network routing follows the shared proxy policy.
fn sam_image_url(raw:&str)->Option<Url>{
    if raw.len()>4096 || raw.chars().any(char::is_control){return None;}
    let mut url=Url::parse(raw).ok()?;
    if !matches!(url.scheme(),"https"|"http")||!url.username().is_empty()||url.password().is_some()||url.port().is_some(){return None;}
    let host=url.host_str()?;
    if !["componentsearchengine.com","samacsys.com"].iter().any(|d|host==*d||host.ends_with(&format!(".{d}"))){return None;}
    if url.scheme()=="http"{url.set_scheme("https").ok()?;}
    url.set_fragment(None);
    Some(url)
}
async fn sam_3d(raw:Option<&str>)->Tile{
    let Some(raw)=raw.filter(|s|!s.is_empty()) else{return Tile::missing("No 3D preview");};
    let Some(url)=sam_image_url(raw) else{return Tile::missing("3D image origin not supported");};
    let Ok(builder)=crate::network::configure(Client::builder()) else{return Tile::missing("Network settings invalid");};
    let Ok(client)=builder.https_only(true).redirect(reqwest::redirect::Policy::none())
        .connect_timeout(Duration::from_secs(8)).timeout(Duration::from_secs(20))
        .user_agent("AltiumLibraryLoaderV2.3").build() else{return Tile::missing("Unavailable");};
    fetch_png(&client,url).await
}
pub async fn get(source:&str,id:&str,mpn:&str,mfr:&str,image_3d:Option<&str>)->[Tile;3] {
    match source {
        "snap_magic"=>{
            let Ok(builder)=crate::network::configure(Client::builder()) else{return std::array::from_fn(|_|Tile::missing("Network settings invalid"));};
            let Ok(c)=builder.https_only(true).redirect(reqwest::redirect::Policy::none())
                .connect_timeout(Duration::from_secs(8)).timeout(Duration::from_secs(20))
                .user_agent("AltiumRLoader/0.1").build() else { return std::array::from_fn(|_|Tile::missing("Unavailable")); };
            let (a,b,c)=tokio::join!(snap(&c,mpn,mfr,"Symbol"),snap(&c,mpn,mfr,"Footprint"),snap(&c,mpn,mfr,"3Dmodel"));
            [a,b,c]
        }
        "samac_sys"=>{
            let Ok(p)=samacsys::Provider::new() else {return std::array::from_fn(|_|Tile::missing("Unavailable"));};
            let (a,b,c)=tokio::join!(sam(&p,id,samacsys::Preview::Symbol),sam(&p,id,samacsys::Preview::Footprint),sam_3d(image_3d));
            [a,b,c]
        }
        _=>std::array::from_fn(|_|Tile::missing("Not supported")),
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test] fn observed_paths_and_input() {
        assert_eq!(snap_url("444322402","Molex","3Dmodel").unwrap().as_str(),"https://snapeda.s3.amazonaws.com/partimage/Molex/444322402-3Dmodel.png");
        let u=snap_url("A+B","Texas Instruments","Symbol").unwrap();
        assert_eq!(u.host_str(),Some("snapeda.s3.amazonaws.com"));
        assert!(u.as_str().contains("Texas%20Instruments"));
        assert!(snap_url("../a","Molex","Symbol").is_none());
        assert!(snap_url("A","..","Symbol").is_none());
        assert!(snap_url("A","Molex","../../x").is_none());
    }
    #[test] fn sam_image_origin_policy(){
        assert_eq!(sam_image_url("http://ad.componentsearchengine.com/image.png").unwrap().scheme(),"https");
        assert!(sam_image_url("https://cdn.samacsys.com/a.png").is_some());
        for u in ["https://samacsys.com.evil.example/a","https://samacsys.com@evil.example/a","https://127.0.0.1/a","https://samacsys.com:444/a","file:///tmp/a"]{
            assert!(sam_image_url(u).is_none());
        }
    }
    #[test] fn png_dimensions() {
        let mut b=b"\x89PNG\r\n\x1a\n\x00\x00\x00\x0dIHDR\x00\x00\x00\x64\x00\x00\x00\x64\x08\x02\x00\x00\x00\x00\x00\x00\x00".to_vec();
        assert!(valid_png(&b));
        b[16..20].copy_from_slice(&2160u32.to_be_bytes());
        b[20..24].copy_from_slice(&1572u32.to_be_bytes());
        assert!(valid_png(&b)); // dimensions observed in real Molex HAR previews
        b[16..20].copy_from_slice(&4097u32.to_be_bytes());
        assert!(!valid_png(&b));
        assert!(!valid_png(b"<html>"));
    }
}
