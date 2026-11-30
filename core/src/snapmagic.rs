//! Experimental public SnapMagic search, based on the observed web client
//! contract (not the provisioned partner API). No account or download yet.
use reqwest::{Client, Response, header::{HeaderValue, COOKIE, SET_COOKIE}};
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
    #[error("unexpected search response format")] Format,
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
}
pub struct Provider { client: Client }
impl Provider {
    pub fn new() -> Result<Self, Error> {
        Ok(Self { client: Client::builder()
            .https_only(true)
            .redirect(reqwest::redirect::Policy::none())
            .no_proxy()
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
}
fn network(err: reqwest::Error) -> Error {
    if err.is_timeout() { Error::Timeout } else { Error::Network }
}
fn check_status(r: &Response) -> Result<(), Error> {
    if r.status().is_success() { Ok(()) }
    else if r.status().is_redirection() { Err(Error::Redirect) }
    else { Err(Error::Http(r.status().as_u16())) }
}
async fn read_body(mut r: Response) -> Result<Vec<u8>, Error> {
    if r.content_length().is_some_and(|n| n > MAX_BODY as u64) { return Err(Error::TooLarge); }
    let mut data = Vec::new();
    while let Some(chunk) = r.chunk().await.map_err(network)? {
        if chunk.len() > MAX_BODY.saturating_sub(data.len()) { return Err(Error::TooLarge); }
        data.extend_from_slice(&chunk);
    }
    Ok(data)
}
// Only recognize the cookie's exact name, not an attribute or a substring.
fn csrf_cookie(header: &str) -> Option<String> {
    let first = header.split(';').next()?.trim();
    let (name,value) = first.split_once('=')?;
    if name != "csrftoken" || !(16..=128).contains(&value.len())
        || !value.bytes().all(|b| b.is_ascii_alphanumeric()) { return None; }
    Some(value.to_owned())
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
