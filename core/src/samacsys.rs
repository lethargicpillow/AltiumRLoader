use reqwest::{Client, StatusCode, Url};
use serde::Serialize;
use serde_json::Value;
use std::time::Duration;
use zeroize::Zeroizing;

const ORIGIN: &str = "https://ad.componentsearchengine.com";
const AUTH_MAX: usize = 4096;
const SEARCH_MAX: usize = 8 * 1024 * 1024;
const CB_MAX: usize = 8 * 1024 * 1024;
const STEP_MAX: usize = 64 * 1024 * 1024;
const IMAGE_MAX: usize = 8 * 1024 * 1024;

#[derive(Debug, thiserror::Error, PartialEq, Eq)]
pub enum Error {
    #[error("invalid input")]
    Input,
    #[error("HTTP client initialization failed")]
    Client,
    #[error("network or TLS failure")]
    Network,
    #[error("request timed out")]
    Timeout,
    #[error("authentication failed")]
    Unauthorized,
    #[error("access forbidden")]
    Forbidden,
    #[error("redirect rejected")]
    Redirect,
    #[error("HTTP status {0}")]
    Status(u16),
    #[error("response exceeds size limit")]
    TooLarge,
    #[error("unexpected response format")]
    Format,
    #[error("provider returned an error")]
    Provider,
}

// Deliberately not Debug or Serialize. No plaintext persistence here.
pub struct Credentials {
    email: String,
    password: Zeroizing<String>,
}
impl Credentials {
    pub fn new(email: String, password: String) -> Result<Self, Error> {
        let password = Zeroizing::new(password);
        if email.is_empty() || email.len() > 320 || email.contains(':')
            || email.chars().any(char::is_control)
            || password.is_empty() || password.len() > 4096
            || password.chars().any(char::is_control)
        {
            return Err(Error::Input);
        }
        Ok(Self { email, password })
    }
    pub(crate) fn email(&self) -> &str { &self.email }
    pub(crate) fn password(&self) -> &str { self.password.as_str() }
}

#[derive(Clone, Debug, Serialize, PartialEq, Eq)]
pub struct Part {
    pub id: String,
    pub manufacturer: String,
    pub mpn: String,
    pub description: String,
    pub ecad: bool,
    pub model_3d: bool,
}

#[derive(Clone, Copy)]
pub enum Preview { Symbol, Footprint }

pub struct Provider {
    authenticated: Client,
    public: Client,
}
impl Provider {
    pub fn new() -> Result<Self, Error> {
        // Direct connections only in this probe. No inherited proxy credentials.
        fn client() -> Result<Client, Error> {
            Client::builder()
                .https_only(true)
                .redirect(reqwest::redirect::Policy::none())
                .no_proxy()
                .connect_timeout(Duration::from_secs(10))
                .timeout(Duration::from_secs(60))
                .user_agent("AltiumLibraryLoaderV2.3")
                .build().map_err(|_| Error::Client)
        }
        Ok(Self { authenticated: client()?, public: client()? })
    }

    pub async fn login(&self, credentials: &Credentials) -> Result<(), Error> {
        let body = self.get("/ga/auth.txt", &[], Some(credentials), AUTH_MAX).await?;
        if body == b"OK" { Ok(()) } else { Err(Error::Unauthorized) }
    }
    pub async fn search(&self, credentials: &Credentials, keywords: &str, exact: bool)
        -> Result<Vec<Part>, Error>
    {
        let keywords = keywords.trim();
        if keywords.is_empty() || keywords.len() > 1024 || keywords.chars().any(char::is_control) {
            return Err(Error::Input);
        }
        let body = self.get("/ga/search.php", &[("kws", keywords), ("v", "1")],
            Some(credentials), SEARCH_MAX).await?;
        parse_search(&body, keywords, exact)
    }
    pub async fn cb(&self, credentials: &Credentials, id: &str, altium_symbols: bool)
        -> Result<Vec<u8>, Error>
    {
        validate_id(id)?;
        let mut params = vec![("partID", id), ("st", "4"), ("lt", "4"), ("pi", "2")];
        if altium_symbols { params.push(("ver", "2")); }
        let body = self.get("/ga/model.php", &params, Some(credentials), CB_MAX).await?;
        validate_cb(&body)?;
        Ok(body)
    }
    pub async fn step(&self, credentials: &Credentials, id: &str) -> Result<Vec<u8>, Error> {
        validate_id(id)?;
        let body = self.get("/ga/model.php", &[("partID", id), ("pi", "2"), ("step", "1"),
            ("st", "4"), ("lt", "4")], Some(credentials), STEP_MAX).await?;
        validate_step(&body)?;
        Ok(body)
    }
    pub async fn preview(&self, id: &str, kind: Preview) -> Result<Vec<u8>, Error> {
        validate_id(id)?;
        let path = match kind { Preview::Symbol => "/symbol.php", Preview::Footprint => "/footprint.php" };
        let body = self.get(path, &[("partID", id)], None, IMAGE_MAX).await?;
        // Signature check only; callers must decode with image dimension limits.
        if !body.starts_with(b"\x89PNG\r\n\x1a\n") { return Err(Error::Format); }
        Ok(body)
    }

    async fn get(&self, path: &str, params: &[(&str, &str)], credentials: Option<&Credentials>,
        limit: usize) -> Result<Vec<u8>, Error>
    {
        let url = endpoint(path, params, credentials.is_some())?;
        let request = match credentials {
            Some(c) => self.authenticated.get(url).basic_auth(c.email(), Some(c.password())),
            None => self.public.get(url),
        };
        // Never propagate reqwest errors or remote response strings to diagnostics.
        let mut response = request.send().await.map_err(network_error)?;
        check_status(response.status())?;
        if response.content_length().is_some_and(|n| n > limit as u64) {
            return Err(Error::TooLarge);
        }
        let mut body = Vec::new();
        while let Some(chunk) = response.chunk().await.map_err(network_error)? {
            if chunk.len() > limit.saturating_sub(body.len()) { return Err(Error::TooLarge); }
            body.extend_from_slice(&chunk);
        }
        Ok(body)
    }
}

fn endpoint(path: &str, params: &[(&str, &str)], authenticated: bool) -> Result<Url, Error> {
    let allowed = if authenticated {
        matches!(path, "/ga/auth.txt" | "/ga/search.php" | "/ga/model.php")
    } else {
        matches!(path, "/symbol.php" | "/footprint.php")
    };
    if !allowed { return Err(Error::Input); }
    let mut url = Url::parse(ORIGIN).map_err(|_| Error::Input)?;
    url.set_path(path);
    if !params.is_empty() { url.query_pairs_mut().extend_pairs(params.iter().copied()); }
    else if path == "/ga/auth.txt" { url.set_query(Some("")); }
    Ok(url)
}

fn network_error(err: reqwest::Error) -> Error {
    if err.is_timeout() { Error::Timeout } else { Error::Network }
}
fn check_status(status: StatusCode) -> Result<(), Error> {
    if status.is_success() { Ok(()) }
    else if status.is_redirection() { Err(Error::Redirect) }
    else if status == StatusCode::UNAUTHORIZED { Err(Error::Unauthorized) }
    else if status == StatusCode::FORBIDDEN { Err(Error::Forbidden) }
    else { Err(Error::Status(status.as_u16())) }
}
fn validate_id(id: &str) -> Result<(), Error> {
    if id.is_empty() || id.len() > 20 || !id.bytes().all(|b| b.is_ascii_digit()) {
        Err(Error::Input)
    } else { Ok(()) }
}
fn text(value: Option<&Value>) -> Result<String, Error> {
    match value {
        Some(Value::String(s)) => Ok(s.clone()),
        None | Some(Value::Null) => Ok(String::new()),
        _ => Err(Error::Format),
    }
}
fn flag(value: &Value) -> Result<bool, Error> {
    match value {
        Value::Bool(v) => Ok(*v),
        Value::Number(n) if n.as_u64() == Some(0) => Ok(false),
        Value::Number(n) if n.as_u64() == Some(1) => Ok(true),
        Value::String(s) if s == "0" => Ok(false),
        Value::String(s) if s == "1" => Ok(true),
        _ => Err(Error::Format),
    }
}

pub fn parse_search(body: &[u8], keywords: &str, exact: bool) -> Result<Vec<Part>, Error> {
    if body.starts_with(b"Error:") { return Err(Error::Provider); }
    let data: Value = serde_json::from_slice(body).map_err(|_| Error::Format)?;
    let root = data.as_object().ok_or(Error::Format)?;
    let count = root.get("PartCount").and_then(|v| v.as_u64().or_else(|| v.as_str()?.parse().ok()))
        .ok_or(Error::Format)?;
    let parts = match root.get("Parts") {
        Some(Value::Object(parts)) => parts,
        None | Some(Value::Null) if count == 0 => return Ok(Vec::new()),
        _ => return Err(Error::Format),
    };
    let mut out = Vec::new();
    for (key, value) in parts {
        let id = key.strip_prefix("pid").ok_or(Error::Format)?;
        validate_id(id).map_err(|_| Error::Format)?;
        let p = value.as_object().ok_or(Error::Format)?;
        let mpn = text(p.get("PartNumber"))?;
        if mpn.is_empty() { return Err(Error::Format); }
        let ecad = match p.get("Symbol") {
            Some(Value::Null) => false,
            Some(Value::String(s)) => s != "null",
            _ => return Err(Error::Format),
        };
        let model_3d = flag(p.get("Have3D").ok_or(Error::Format)?)?;
        if exact && mpn != keywords { continue; }
        out.push(Part {
            id: id.to_owned(), manufacturer: text(p.get("Manufacturer"))?,
            description: text(p.get("Description"))?, mpn, ecad, model_3d,
        });
    }
    // ECAD+3D, ECAD only, 3D only, no models. Stable tie-break by ID.
    out.sort_by(|a,b| (b.ecad,b.model_3d).cmp(&(a.ecad,a.model_3d)).then(a.id.cmp(&b.id)));
    Ok(out)
}

// Preliminary wire validation, NOT the future typed CB parser.
fn validate_cb(body: &[u8]) -> Result<(), Error> {
    let s = std::str::from_utf8(body).map_err(|_| Error::Format)?;
    let s = s.trim_start_matches('\u{feff}').trim();
    if s.starts_with("Error:") { return Err(Error::Provider); }
    if s.starts_with('<') || s.contains('\0') { return Err(Error::Format); }
    if !s.lines().any(|l| l.starts_with("CreateFootprintInLib, "))
        || !s.lines().any(|l| l.starts_with("CreateComponentInLib, "))
    { return Err(Error::Format); }
    Ok(())
}
fn validate_step(body: &[u8]) -> Result<(), Error> {
    let s = std::str::from_utf8(body).map_err(|_| Error::Format)?.trim();
    if s.starts_with("Error:") { return Err(Error::Provider); }
    if s.starts_with("ISO-10303-21;") && s.ends_with("END-ISO-10303-21;") { Ok(()) }
    else { Err(Error::Format) }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn origins_and_encoding() {
        let u = endpoint("/ga/search.php", &[("kws", "A+B & /?")], true).unwrap();
        assert_eq!(u.host_str(), Some("ad.componentsearchengine.com"));
        assert_eq!(u.scheme(), "https");
        assert_eq!(u.query_pairs().next().unwrap().1, "A+B & /?");
        for path in ["https://evil.invalid", "//evil.invalid", "/symbol.php", "/ga/auth.txt?x"] {
            assert_eq!(endpoint(path, &[], true), Err(Error::Input));
        }
        assert_eq!(endpoint("/ga/model.php", &[], false), Err(Error::Input));
        assert_eq!(endpoint("/ga/auth.txt", &[], true).unwrap().query(), Some(""));
        assert!(validate_id("../1").is_err());
    }
    #[test]
    fn status_mapping() {
        assert_eq!(check_status(StatusCode::FOUND), Err(Error::Redirect));
        assert_eq!(check_status(StatusCode::UNAUTHORIZED), Err(Error::Unauthorized));
        assert_eq!(check_status(StatusCode::FORBIDDEN), Err(Error::Forbidden));
        assert_eq!(check_status(StatusCode::OK), Ok(()));
    }
    #[test]
    fn search_categories_and_exact() {
        let data = br#"{"PartCount":4,"Parts":{"pid1":{"PartNumber":"A","Symbol":null,"Have3D":0},"pid2":{"PartNumber":"B","Symbol":"s","Have3D":0},"pid3":{"PartNumber":"C","Symbol":null,"Have3D":"1"},"pid4":{"PartNumber":"A","Symbol":"s","Have3D":1}}}"#;
        let result = parse_search(data, "", false).unwrap();
        assert_eq!(result.iter().map(|p| p.id.as_str()).collect::<Vec<_>>(), ["4","2","3","1"]);
        assert_eq!(parse_search(data,"A",true).unwrap().len(),2);
        assert!(parse_search(br#"{"PartCount":0}"#, "", false).unwrap().is_empty());
        assert!(parse_search(b"<html>", "", false).is_err());
        assert!(parse_search(br#"{"PartCount":1,"Parts":{"pid/1":{}}}"#, "", false).is_err());
    }
    #[test]
    fn model_response_checks() {
        assert!(validate_cb(b"part\r\nCreateFootprintInLib, fp, x\r\nCreateComponentInLib, sym, x").is_ok());
        assert!(validate_cb(b"Error: unreleased").is_err());
        assert!(validate_cb(b"<html>login</html>").is_err());
        assert!(validate_step(b"ISO-10303-21;\nEND-ISO-10303-21;").is_ok());
        assert!(validate_step(b"<html>").is_err());
    }
    #[test]
    fn credential_input_validation() {
        assert!(Credentials::new("a:b".into(),"test".into()).is_err());
        assert!(Credentials::new("a@b.example".into(), "".into()).is_err());
        assert!(Credentials::new("a@b.example".into(), "test".into()).is_ok());
    }
}
