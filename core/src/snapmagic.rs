//! Experimental public SnapMagic search, based on the observed web client
//! contract (not the provisioned partner API). Session-only download probe.
use reqwest::{Client, Response, Url, header::{HeaderValue, COOKIE, SET_COOKIE, LOCATION}};
use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::{collections::HashSet, time::Duration};
use zeroize::Zeroizing;

const LOGIN: &str = "https://www.snapeda.com/account/login/";
const SEARCH: &str = "https://www.snapeda.com/api/v1/search_local_internal";
const REFERER: &str = "https://www.snapeda.com/search/";
const MAX_BODY: usize = 8 * 1024 * 1024;
const MAX_RESULTS: usize = 100;

#[derive(Debug, thiserror::Error, PartialEq, Eq)]
pub enum Error {
    #[error("invalid search query")] Input,
    #[error("HTTP client initialization failed")] Client,
    #[error("request timed out")] Timeout,
    #[error("network or TLS failure")] Network,
    #[error("HTTP {0}")] Http(u16),
    #[error("redirect rejected")] Redirect,
    #[error("public search token unavailable")] Csrf,
    #[error("response exceeds size limit")] TooLarge,
    #[error("unexpected response format")] Format,
    #[error("login was not confirmed")] Login,
    #[error("provider rejected download: {0}")] Download(&'static str),
    #[error("download host not approved")] DownloadHost,
}
#[derive(Debug, Serialize, PartialEq, Eq)]
pub struct Candidate {
    pub id: String,
    pub mpn: String,
    pub manufacturer: String,
    pub description: String,
    pub package: Option<String>,
    pub symbol: Option<bool>,
    pub footprint: Option<bool>,
    pub model_3d: Option<bool>,
    pub symbol_model_id: Option<u64>,
}
#[derive(Deserialize)]
struct SearchResponse { results: Vec<Row> }
#[derive(Deserialize)]
struct Row {
    unipart_id: String,
    part_number: String,
    manufacturer: String,
    #[serde(default)] short_description: Option<String>,
    #[serde(default)] package_type: Option<String>,
    #[serde(default)] has_symbol: Value,
    #[serde(default)] has_footprint: Value,
    #[serde(default)] has_3d: Value,
    #[serde(default)] te_param: Value,
}
pub struct Provider { client: Client }
// Session cookies are never serialized, logged, or saved. No Debug implementation.
pub struct Session { csrf: Zeroizing<String>, session: Zeroizing<String> }

pub struct Artifact { pub filename: &'static str, pub bytes: Vec<u8> }
impl Provider {
    pub fn new() -> Result<Self, Error> {
        Ok(Self { client: crate::network::configure(Client::builder()).map_err(|_| Error::Client)?
            .https_only(true)
            .redirect(reqwest::redirect::Policy::none())
            .connect_timeout(Duration::from_secs(10))
            .timeout(Duration::from_secs(25))
            .user_agent("AltiumRLoader/0.1")
            .build().map_err(|_| Error::Client)? })
    }
    pub async fn search(&self, keyword: &str) -> Result<Vec<Candidate>, Error> {
        let q = keyword.trim();
        if q.is_empty() || q.len() > 512 || q.chars().any(char::is_control) { return Err(Error::Input); }
        // Obtain a fresh anonymous CSRF cookie. Do not follow redirects, read
        // account cookies from browsers, or persist any cookies.
        let page = self.client.get(LOGIN).send().await.map_err(network)?;
        check_status(&page)?;
        let token = page.headers().get_all(SET_COOKIE).iter()
            .filter_map(|v| v.to_str().ok()).find_map(csrf_cookie).ok_or(Error::Csrf)?;
        let token = Zeroizing::new(token);
        // Drain the bounded login response to permit connection reuse.
        read_body(page).await?;
        let mut cookie = HeaderValue::from_str(&format!("csrftoken={}",token.as_str())).map_err(|_| Error::Csrf)?;
        cookie.set_sensitive(true);
        let mut csrf = HeaderValue::from_str(token.as_str()).map_err(|_| Error::Csrf)?;
        csrf.set_sensitive(true);
        let response = self.client.post(SEARCH)
            .header(COOKIE,cookie).header("X-CSRFToken",csrf)
            .header("X-Requested-With","XMLHttpRequest")
            .header("Referer",REFERER)
            .header("Origin","https://www.snapeda.com")
            .header("Accept","application/json")
            .form(&[("q",q)]).send().await.map_err(network)?;
        check_status(&response)?;
        parse_search(&read_body(response).await?)
    }

    // Observed Django form login. A redirect alone is NOT proof of login.
    // Accept a fresh session cookie only on a same-origin home redirect.
    pub async fn login(&self, username: &str, password: &str) -> Result<Session, Error> {
        if username.trim().is_empty() || username.len() > 320 || password.is_empty()
            || password.len() > 4096 || username.chars().any(char::is_control)
            || password.chars().any(char::is_control) { return Err(Error::Input); }
        let page = self.client.get(LOGIN).send().await.map_err(network)?;
        check_status(&page)?;
        let csrf = Zeroizing::new(response_cookie(&page, "csrftoken").ok_or(Error::Csrf)?);
        let anon = response_cookie(&page, "sessionid").map(Zeroizing::new);
        read_body(page).await?;
        let cookie = session_header(csrf.as_str(), anon.as_deref().map(String::as_str))?;
        let response = self.client.post(LOGIN).header(COOKIE,cookie)
            .header("Referer", LOGIN).header("Origin","https://www.snapeda.com")
            .form(&[("csrfmiddlewaretoken",csrf.as_str()),("username",username),("password",password)])
            .send().await.map_err(network)?;
        if !matches!(response.status().as_u16(),301|302|303) {
            if !response.status().is_success() { check_status(&response)?; }
            return Err(Error::Login);
        }
        let target = response.headers().get(LOCATION).and_then(|v| v.to_str().ok()).ok_or(Error::Login)?;
        if !valid_login_target(target) { return Err(Error::Login); }
        let session = Zeroizing::new(response_cookie(&response,"sessionid").ok_or(Error::Login)?);
        if anon.as_ref().is_some_and(|a| a.as_str() == session.as_str()) { return Err(Error::Login); }
        let fresh_csrf = response_cookie(&response,"csrftoken").map(Zeroizing::new).unwrap_or(csrf);
        Ok(Session { csrf:fresh_csrf, session })
    }
    pub async fn fetch_altium(&self, session: &Session, id: &str) -> Result<Artifact, Error> {
        validate_id(id)?;
        // Resolve the provider's model ID from the selected unipart ID, not MPN.
        let info = self.client.get(format!("https://www.snapeda.com/api/get_part_for_unipart/{id}"))
            .header("Accept","application/json").send().await.map_err(network)?;
        check_status(&info)?;
        let info: Value = serde_json::from_slice(&read_body(info).await?).map_err(|_| Error::Format)?;
        let default_model = info.get("part_id").and_then(positive_id).ok_or(Error::Format)?;
        // Reference implementation prefers the symbol model in search metadata.
        // Only accept it from a result with the exact selected unipart ID.
        let preferred = match self.search(id).await {
            Ok(rows) => rows.into_iter().find(|r| r.id == id).and_then(|r| r.symbol_model_id),
            Err(_) => None,
        };
        let model = preferred.unwrap_or(default_model);
        eprintln!("SnapMagic: unipart={id}, detail model={default_model}, search symbol model={}, selected model={model}, format=altium_native",
            preferred.map(|v| v.to_string()).unwrap_or_else(|| "unavailable".into()));
        let response = self.client.get(format!("https://www.snapeda.com/parts/snapapi/download-component/{model}/{id}/altium_native"))
            .header(COOKIE,session_header(session.csrf.as_str(),Some(session.session.as_str()))?)
            .header("Referer","https://www.snapeda.com/").header("Accept","application/json")
            .send().await.map_err(network)?;
        check_status(&response)?;
        let response_bytes = Zeroizing::new(read_body(response).await?);
        let meta: Value = serde_json::from_slice(&response_bytes).map_err(|_| Error::Format)?;
        if let Some(reason) = download_rejection(&meta) { return Err(Error::Download(reason)); }
        let url = artifact_url(meta.get("url").and_then(Value::as_str).ok_or(Error::Format)?)?;
        // No session cookie, referer, or authorization is forwarded to storage.
        // No automatic redirects, including for the artifact.
        let response = self.client.get(url).send().await.map_err(network)?;
        check_status(&response)?;
        let bytes = read_limited(response, 64 * 1024 * 1024).await?;
        let filename = artifact_name(&bytes).ok_or(Error::Format)?;
        Ok(Artifact { filename, bytes })
    }
}
fn network(err: reqwest::Error) -> Error {
    if err.is_timeout() { Error::Timeout } else { Error::Network }
}
fn check_status(r: &Response) -> Result<(), Error> {
    if r.status().is_success() { Ok(()) }
    else if r.status().is_redirection() { Err(Error::Redirect) }
    else { Err(Error::Http(r.status().as_u16())) }
}
async fn read_body(r: Response) -> Result<Vec<u8>, Error> { read_limited(r, MAX_BODY).await }
async fn read_limited(mut r: Response, limit: usize) -> Result<Vec<u8>, Error> {
    if r.content_length().is_some_and(|n| n > limit as u64) { return Err(Error::TooLarge); }
    let mut data = Vec::new();
    while let Some(chunk) = r.chunk().await.map_err(network)? {
        if chunk.len() > limit.saturating_sub(data.len()) { return Err(Error::TooLarge); }
        data.extend_from_slice(&chunk);
    }
    Ok(data)
}
fn validate_id(id: &str) -> Result<(), Error> {
    if id.is_empty() || id.len() > 20 || !id.bytes().all(|b| b.is_ascii_digit()) { Err(Error::Input) } else { Ok(()) }
}
fn response_cookie(r: &Response, name: &str) -> Option<String> {
    r.headers().get_all(SET_COOKIE).iter().filter_map(|v| v.to_str().ok())
        .find_map(|v| named_cookie(v,name))
}
fn named_cookie(header: &str, key: &str) -> Option<String> {
    let (name,value) = header.split(';').next()?.trim().split_once('=')?;
    if name != key || !(16..=128).contains(&value.len())
        || !value.bytes().all(|b| b.is_ascii_alphanumeric()) { return None; }
    Some(value.to_owned())
}
fn session_header(csrf: &str, session: Option<&str>) -> Result<HeaderValue, Error> {
    let raw = Zeroizing::new(match session {
        Some(s) => format!("csrftoken={csrf}; sessionid={s}"),
        None => format!("csrftoken={csrf}"),
    });
    let mut value = HeaderValue::from_str(raw.as_str()).map_err(|_| Error::Csrf)?;
    value.set_sensitive(true);
    Ok(value)
}
fn valid_login_target(target: &str) -> bool {
    let Ok(base) = Url::parse(LOGIN) else { return false; };
    let Ok(url) = base.join(target) else { return false; };
    url.scheme()=="https" && url.host_str()==Some("www.snapeda.com")
        && url.port().is_none() && url.username().is_empty() && url.password().is_none()
        && matches!(url.path(),"/home/"|"/home"|"/")
}
fn artifact_url(raw: &str) -> Result<Url, Error> {
    let url = Url::parse(raw).map_err(|_| Error::DownloadHost)?;
    // Exact bucket observed in reference docs; expand only on evidence.
    if url.scheme() != "https" || url.host_str() != Some("snapeda.s3.amazonaws.com")
        || url.port().is_some() || !url.username().is_empty() || url.password().is_some()
        || url.fragment().is_some() { return Err(Error::DownloadHost); }
    Ok(url)
}
fn artifact_name(bytes: &[u8]) -> Option<&'static str> {
    if bytes.starts_with(b"PK\x03\x04") { Some("model.zip") }
    else if bytes.starts_with(&[0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1]) { Some("model.cfb") }
    else { None }
}
// Only recognize the cookie's exact name, not an attribute or a substring.
fn csrf_cookie(header: &str) -> Option<String> {
    let first = header.split(';').next()?.trim();
    let (name,value) = first.split_once('=')?;
    if name != "csrftoken" || !(16..=128).contains(&value.len())
        || !value.bytes().all(|b| b.is_ascii_alphanumeric()) { return None; }
    Some(value.to_owned())
}
fn positive_id(v: &Value) -> Option<u64> {
    v.as_u64().or_else(|| v.as_str()?.parse::<u64>().ok()).filter(|n| *n > 0)
}
fn symbol_model_id(te_param: &Value) -> Option<u64> {
    te_param.pointer("/part_images/symbol_id").and_then(positive_id)
}
// Only emit constant diagnostic labels; never log raw server error bodies,
// messages, account information, cookies or signed artifact URLs.
fn download_rejection(meta: &Value) -> Option<&'static str> {
    let err = meta.get("error")?;
    if err.is_null() || err == &Value::Bool(false) || err.as_u64() == Some(0)
        || err.as_str().is_some_and(|s| s.trim().is_empty() || s.trim() == "0" || s.trim().eq_ignore_ascii_case("false")) {
        return None;
    }
    let mut message = Zeroizing::new(String::new());
    for value in [Some(err), err.get("message"), err.get("code"), meta.get("message")] {
        if let Some(s) = value.and_then(Value::as_str) {
            // Bounded diagnostic classification; raw data never leaves this function.
            message.extend(s.chars().take(1024).flat_map(char::to_lowercase));
            message.push(' ');
        }
    }
    let m = message.as_str();
    if ["rate limit","too many","quota","download limit","daily limit"].iter().any(|s| m.contains(s)) {
        Some("possible quota or rate limit")
    } else if ["verify your","verification","confirm your","activate your","email verification"].iter().any(|s| m.contains(s)) {
        Some("possible account verification required")
    } else if ["login","log in","logged in","sign in","sign-in","authentication","session expired","unauthenticated"].iter().any(|s| m.contains(s)) {
        Some("possible login or session required")
    } else if ["permission","forbidden","not authorized","access denied","subscription","upgrade","premium"].iter().any(|s| m.contains(s)) {
        Some("possible account permission or subscription restriction")
    } else if ["not in supported format","unsupported format","format not supported","invalid format","format is not supported"].iter().any(|s| m.contains(s)) {
        Some("unsupported model format")
    } else if ["not found","does not exist","not available","no model","no file","invalid part"].iter().any(|s| m.contains(s)) {
        Some("possible missing model or file")
    } else {
        Some("unclassified application error (raw response withheld)")
    }
}
fn flag(v: &Value) -> Option<bool> {
    match v {
        Value::Bool(b) => Some(*b),
        Value::Number(n) if n.as_u64() == Some(0) => Some(false),
        Value::Number(n) if n.as_u64() == Some(1) => Some(true),
        Value::String(s) if s == "1" || s.eq_ignore_ascii_case("true") => Some(true),
        Value::String(s) if s == "0" || s.eq_ignore_ascii_case("false") => Some(false),
        _ => None,
    }
}
pub fn parse_search(body: &[u8]) -> Result<Vec<Candidate>, Error> {
    let response: SearchResponse = serde_json::from_slice(body).map_err(|_| Error::Format)?;
    let mut seen = HashSet::new();
    let mut rows = Vec::new();
    for r in response.results {
        if r.unipart_id.is_empty() || r.unipart_id.len() > 20
            || !r.unipart_id.bytes().all(|b| b.is_ascii_digit())
            || r.part_number.trim().is_empty() { return Err(Error::Format); }
        if !seen.insert(r.unipart_id.clone()) { continue; }
        rows.push(Candidate {
            id:r.unipart_id,mpn:r.part_number,manufacturer:r.manufacturer,
            description:r.short_description.unwrap_or_default(),package:r.package_type,
            symbol:flag(&r.has_symbol),footprint:flag(&r.has_footprint),model_3d:flag(&r.has_3d),
            symbol_model_id:symbol_model_id(&r.te_param),
        });
        if rows.len() >= MAX_RESULTS { break; }
    }
    Ok(rows)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test] fn cookie_exact_name_and_value() {
        let good = "0123456789abcdef";
        assert_eq!(csrf_cookie(&format!("csrftoken={good}; Path=/; Secure")).as_deref(),Some(good));
        for invalid in ["othercsrftoken=0123456789abcdef","other=x; csrftoken=0123456789abcdef","csrftoken=abc","csrftoken=0123456789abcd=; Path=/","csrftoken=0123456789abcd\\r\\n"] {
            assert!(csrf_cookie(invalid).is_none());
        }
    }
    #[test] fn session_and_artifact_boundaries() {
        assert!(valid_login_target("/home/"));
        assert!(!valid_login_target("https://evil.invalid/home/"));
        assert!(!valid_login_target("/account/login/"));
        assert!(artifact_url("https://snapeda.s3.amazonaws.com/media/model.zip?signature=test").is_ok());
        for url in ["http://snapeda.s3.amazonaws.com/model.zip", "https://snapeda.s3.amazonaws.com.evil.invalid/model.zip", "https://user@snapeda.s3.amazonaws.com/model.zip", "https://127.0.0.1/model.zip"] {
            assert!(artifact_url(url).is_err());
        }
        assert!(session_header("abcdefghijklmnop",Some("0123456789abcdef")).unwrap().is_sensitive());
        assert_eq!(artifact_name(b"PK\x03\x04"),Some("model.zip"));
        assert_eq!(artifact_name(b"<html>"),None);
    }
    #[test] fn model_metadata_and_safe_rejections() {
        use serde_json::json;
        assert_eq!(symbol_model_id(&json!({"part_images":{"symbol_id":"42"}})),Some(42));
        assert_eq!(symbol_model_id(&json!({"part_images":{"symbol_id":0}})),None);
        assert_eq!(symbol_model_id(&json!({})),None);
        for value in [json!(null),json!(false),json!(0),json!("false"),json!("")] {
            assert_eq!(download_rejection(&json!({"error":value})),None);
        }
        assert_eq!(download_rejection(&json!({"error":"File is not in supported format"})),Some("unsupported model format"));
        assert_eq!(download_rejection(&json!({"error":true,"message":"Please log in"})),Some("possible login or session required"));
        assert_eq!(download_rejection(&json!({"error":"private@example.invalid secret"})),Some("unclassified application error (raw response withheld)"));
        assert_eq!(download_rejection(&json!({"error":"Daily download limit reached"})),Some("possible quota or rate limit"));
    }
    #[test] fn result_schema_and_unknown_flags() {
        let data = br#"{"results":[{"unipart_id":"12","part_number":"ABC","manufacturer":"M","has_symbol":true,"has_footprint":"1","has_3d":0},{"unipart_id":"13","part_number":"DEF","manufacturer":"N"},{"unipart_id":"12","part_number":"ABC","manufacturer":"M"}]}"#;
        let out = parse_search(data).unwrap();
        assert_eq!(out.len(),2);
        assert_eq!(out[0].symbol,Some(true));
        assert_eq!(out[0].footprint,Some(true));
        assert_eq!(out[0].model_3d,Some(false));
        assert_eq!(out[1].symbol,None);
        assert_eq!(parse_search(br#"{"results":[]}"#).unwrap().len(),0);
        assert_eq!(parse_search(b"<html>challenge</html>"),Err(Error::Format));
        assert_eq!(parse_search(br#"{"results":[{"unipart_id":"../1","part_number":"X","manufacturer":"Y"}]}"#),Err(Error::Format));
    }
}
