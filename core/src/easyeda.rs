//! Independent EasyEDA/LCSC provider. Public, undocumented endpoints.
use reqwest::{Client, Url};
use serde::Serialize;
use serde_json::Value;
use std::time::Duration;

const SEARCH: &str = "https://pro.lceda.cn/api/eda/product/search";
const CAD: &str = "https://easyeda.com/api/products/";
const LIMIT: usize = 16 * 1024 * 1024;

#[derive(Debug, thiserror::Error)]
pub enum Error {
    #[error("invalid query, page or component ID")] Input,
    #[error("client initialization failed")] Client,
    #[error("request timed out")] Timeout,
    #[error("network or TLS failure")] Network,
    #[error("HTTP {0}")] Http(u16),
    #[error("response too large")] TooLarge,
    #[error("unexpected response format")] Format,
    #[error("provider rejected request")] Rejected,
}
#[derive(Debug, Clone, Serialize, PartialEq, Eq)]
pub struct Candidate {
    pub id: String,
    pub mpn: String,
    pub manufacturer: String,
    pub package: String,
    pub description: String,
    pub has_library: Option<bool>,
}
#[derive(Debug, Serialize)]
pub struct Page {
    pub page: u32,
    pub page_size: u32,
    pub total: u64,
    pub items: Vec<Candidate>,
}
pub struct Provider { client: Client }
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
    async fn get(&self, url: Url) -> Result<Value, Error> {
        let mut resp = self.client.get(url).header("Accept", "application/json")
            .send().await.map_err(network)?;
        if !resp.status().is_success() { return Err(Error::Http(resp.status().as_u16())); }
        if resp.content_length().is_some_and(|n| n > LIMIT as u64) { return Err(Error::TooLarge); }
        let mut bytes = Vec::new();
        while let Some(chunk) = resp.chunk().await.map_err(network)? {
            if chunk.len() > LIMIT.saturating_sub(bytes.len()) { return Err(Error::TooLarge); }
            bytes.extend_from_slice(&chunk);
        }
        serde_json::from_slice(&bytes).map_err(|_| Error::Format)
    }
    pub async fn search(&self, keyword: &str, page: u32, page_size: u32) -> Result<Page, Error> {
        let url = search_url(keyword, page, page_size)?;
        parse_page(self.get(url).await?, page, page_size)
    }
    pub async fn cad(&self, id: &str) -> Result<Value, Error> {
        let url = cad_url(id)?;
        let data = self.get(url).await?;
        if data.get("success") == Some(&Value::Bool(false)) { return Err(Error::Rejected); }
        let result = data.get("result").filter(|x| x.is_object()).ok_or(Error::Format)?;
        // Diagnostic CAD envelope, not yet validated geometry or Altium format.
        if !result.get("dataStr").is_some_and(|v| v.is_object() || v.is_string())
            || !result.get("packageDetail").is_some_and(|v| v.is_object()) {
            return Err(Error::Format);
        }
        Ok(data)
    }
}
fn network(e: reqwest::Error) -> Error {
    if e.is_timeout() { Error::Timeout } else { Error::Network }
}
pub fn normalize_id(s: &str) -> Result<String, Error> {
    let s = s.trim();
    let tail = s.get(1..).ok_or(Error::Input)?;
    if !matches!(s.as_bytes().first(), Some(b'C' | b'c')) || tail.is_empty() ||
        tail.len() > 12 || !tail.bytes().all(|b| b.is_ascii_digit()) {
        return Err(Error::Input);
    }
    Ok(s.to_ascii_uppercase())
}
fn cad_url(id: &str) -> Result<Url, Error> {
    Url::parse(&format!("{CAD}{}/components", normalize_id(id)?)).map_err(|_| Error::Input)
}
fn search_url(keyword: &str, page: u32, size: u32) -> Result<Url, Error> {
    let k = keyword.trim();
    if !(2..=100).contains(&k.chars().count()) || k.chars().any(char::is_control)
        || !(1..=1000).contains(&page) || !(10..=50).contains(&size) {
        return Err(Error::Input);
    }
    let mut u = Url::parse(SEARCH).map_err(|_| Error::Input)?;
    u.query_pairs_mut().append_pair("keyword", k).append_pair("type", "3")
        .append_pair("currPage", &page.to_string()).append_pair("pageSize", &size.to_string());
    Ok(u)
}
fn number(v: Option<&Value>) -> Option<u64> {
    v.and_then(|x| x.as_u64().or_else(|| x.as_str()?.parse().ok()))
}
fn field(row: &Value, names: &[&str]) -> String {
    names.iter().filter_map(|n| row.get(*n)?.as_str()).map(str::trim)
        .find(|s| !s.is_empty()).unwrap_or("").to_owned()
}
fn flag(v: Option<&Value>) -> Option<bool> {
    match v? {
        Value::Bool(b) => Some(*b),
        Value::Number(n) if n.as_u64() == Some(0) => Some(false),
        Value::Number(n) if n.as_u64() == Some(1) => Some(true),
        Value::String(s) if s == "0" || s.eq_ignore_ascii_case("false") => Some(false),
        Value::String(s) if s == "1" || s.eq_ignore_ascii_case("true") => Some(true),
        _ => None,
    }
}
pub fn parse_page(data: Value, page: u32, page_size: u32) -> Result<Page, Error> {
    if number(data.get("code")) != Some(200) { return Err(Error::Rejected); }
    let result = data.get("result").ok_or(Error::Format)?;
    let total = number(result.get("total")).ok_or(Error::Format)?;
    let rows = result.get("productList").and_then(Value::as_array).ok_or(Error::Format)?;
    let mut seen = std::collections::HashSet::new();
    let mut items = Vec::new();
    for row in rows {
        let Ok(id) = normalize_id(&field(row, &["code", "number"])) else { continue };
        if !seen.insert(id.clone()) { continue; }
        items.push(Candidate { id,
            mpn: field(row, &["model", "mpn"]),
            manufacturer: field(row, &["brandName", "manufacturer"]),
            package: field(row, &["standard", "package"]),
            description: field(row, &["name", "desc"]),
            has_library: flag(row.get("hasDevice")),
        });
        if items.len() == page_size as usize { break; }
    }
    Ok(Page { page, page_size, total, items })
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test] fn endpoints() {
        assert_eq!(normalize_id("c123").unwrap(), "C123");
        for bad in ["C../1", "C", "C1?x", "ç123", "C1234567890123"] { assert!(cad_url(bad).is_err()); }
        assert_eq!(cad_url("C12").unwrap().as_str(), "https://easyeda.com/api/products/C12/components");
        let u = search_url("A+B & C", 2, 20).unwrap();
        assert_eq!(u.host_str(), Some("pro.lceda.cn"));
        assert_eq!(u.query_pairs().next().unwrap().1, "A+B & C");
        assert!(search_url("ok", 0, 20).is_err());
    }
    #[test] fn response() {
        let p = parse_page(serde_json::json!({"code":"200","result":{"total":3,"productList":[
            {"code":"c1","model":"M","brandName":"B","hasDevice":true},
            {"code":"C1"},{"number":"C2","hasDevice":0},{"code":"../../x"}]}}),1,10).unwrap();
        assert_eq!(p.items.len(),2);
        assert_eq!(p.items[0].has_library,Some(true));
        assert_eq!(p.items[1].has_library,Some(false));
        assert!(parse_page(serde_json::json!({"code":200}),1,10).is_err());
    }
}
