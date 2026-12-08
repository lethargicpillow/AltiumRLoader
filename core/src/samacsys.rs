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
    pub image_3d_url: Option<String>,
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
        let body = self.search_body(credentials, keywords).await?;
        parse_search(&body, keywords.trim(), exact)
    }
    async fn search_body(&self, credentials: &Credentials, keywords: &str) -> Result<Vec<u8>, Error> {
        let keywords = keywords.trim();
        if keywords.is_empty() || keywords.len() > 1024 || keywords.chars().any(char::is_control) {
            return Err(Error::Input);
        }
        self.get("/ga/search.php", &[("kws", keywords), ("v", "1")],
            Some(credentials), SEARCH_MAX).await
    }
    /// Explicit live diagnostic; no raw body, headers, URL or credential values emitted.
    pub async fn diagnose_search(&self, credentials: &Credentials, keywords: &str) -> Result<Value, Error> {
        let body = self.search_body(credentials, keywords).await?;
        Ok(search_diagnostic(&body))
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

// Live responses use explicit PartID; older responses used pid-prefixed keys.
fn search_part_id(key: &str, part: &serde_json::Map<String, Value>) -> Result<String, Error> {
    let legacy = key.strip_prefix("pid").filter(|id| validate_id(id).is_ok());
    match part.get("PartID") {
        Some(value) => {
            let number = match value {
                Value::Number(n) => n.as_u64(),
                Value::String(s) if validate_id(s).is_ok() => s.parse::<u64>().ok(),
                _ => None,
            }.filter(|n| *n > 0).ok_or(Error::Format)?;
            if let Some(old) = legacy {
                if old.parse::<u64>().ok() != Some(number) { return Err(Error::Format); }
            }
            Ok(number.to_string())
        }
        None => Ok(legacy.ok_or(Error::Format)?.to_owned()),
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
        let p = value.as_object().ok_or(Error::Format)?;
        let id = search_part_id(key, p)?;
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
            id, manufacturer: text(p.get("Manufacturer"))?,
            description: text(p.get("Description"))?, mpn, ecad, model_3d ,
            image_3d_url: p.get("Image3D").and_then(Value::as_str).filter(|s|s.len()<=4096).map(str::to_owned),
        });
    }
    // ECAD+3D, ECAD only, 3D only, no models. Stable tie-break by ID.
    out.sort_by(|a,b| (b.ecad,b.model_3d).cmp(&(a.ecad,a.model_3d)).then(a.id.cmp(&b.id)));
    Ok(out)
}

// Diagnostic output is deliberately structural: never emit arbitrary remote keys,
// strings, part IDs, descriptions, URLs or response snippets.
fn value_kind(v: Option<&Value>) -> &'static str {
    match v {
        None => "missing",
        Some(Value::Null) => "null",
        Some(Value::Bool(_)) => "bool",
        Some(Value::Number(_)) => "number",
        Some(Value::String(_)) => "string",
        Some(Value::Array(_)) => "array",
        Some(Value::Object(_)) => "object",
    }
}
fn flag_shape(v: Option<&Value>) -> &'static str {
    match v {
        Some(Value::Bool(true)) => "bool:true",
        Some(Value::Bool(false)) => "bool:false",
        Some(Value::Number(n)) if n.as_u64()==Some(0) => "number:0",
        Some(Value::Number(n)) if n.as_u64()==Some(1) => "number:1",
        Some(Value::String(s)) => match s.as_str() {
            "0"=>"string:0", "1"=>"string:1", "true"=>"string:true", "false"=>"string:false",
            "True"=>"string:True", "False"=>"string:False", "Y"=>"string:Y", "N"=>"string:N",
            "yes"=>"string:yes", "no"=>"string:no", "null"=>"string:null", ""=>"string:empty",
            _=>"string:other",
        },
        _=>value_kind(v),
    }
}
fn search_diagnostic(body: &[u8]) -> Value {
    use serde_json::json;
    use std::collections::BTreeMap;
    let bom = body.starts_with(b"\xef\xbb\xbf");
    let plain = if bom { &body[3..] } else { body };
    let leading = plain.iter().position(|b| !b.is_ascii_whitespace()).unwrap_or(plain.len());
    let trimmed = &plain[leading..];
    let kind = if trimmed.starts_with(b"<") { "markup" }
        else if trimmed.starts_with(b"Error:") { "provider-error" }
        else if trimmed.starts_with(b"{") { "object-like" }
        else if trimmed.starts_with(b"[") { "array-like" }
        else if trimmed.starts_with(b"\x1f\x8b") { "gzip" }
        else if trimmed.is_empty() { "empty" }
        else { "other" };
    let mut report = json!({
        "response_bytes": body.len(), "utf8_bom": bom, "body_kind":kind,
        "parser_result": match parse_search(body,"",false) {
            Ok(rows)=>json!({"ok":true,"rows":rows.len()}),
            Err(e)=>json!({"ok":false,"error":e.to_string()}),
        }
    });
    let data: Value = match serde_json::from_slice(plain) {
        Ok(v)=>v,
        Err(e)=>{
            report["json_error"]=json!({"category":format!("{:?}",e.classify()),"line":e.line(),"column":e.column()});
            return report;
        }
    };
    report["root_type"]=json!(value_kind(Some(&data)));
    let root = match data.as_object() {
        Some(r)=>r,
        None=>{
            if let Some(a)=data.as_array() { report["root_array_length"]=json!(a.len()); }
            return report;
        }
    };
    let recognized = ["PartCount","Parts","ROOT","root","data","result","results","error","Error","message","status","partCount","parts","count"];
    report["known_root_fields"]=json!(recognized.iter().filter(|k|root.contains_key(**k)).map(|k|(*k,value_kind(root.get(*k)))).collect::<BTreeMap<_,_>>());
    report["root_field_count"]=json!(root.len());
    let root = root.get("ROOT").and_then(Value::as_object)
        .or_else(||root.get("data").and_then(Value::as_object))
        .unwrap_or(root);
    let count=root.get("PartCount").or_else(||root.get("partCount"));
    report["count_type"]=json!(value_kind(count));
    report["count_numeric"]=json!(count.and_then(|v|v.as_u64().or_else(||v.as_str()?.parse::<u64>().ok())));
    let parts=root.get("Parts").or_else(||root.get("parts"));
    report["parts_type"]=json!(value_kind(parts));
    let mut rows: Vec<(&str,&Value)> = Vec::new();
    if let Some(obj)=parts.and_then(Value::as_object) {
        rows.extend(obj.iter().map(|(k,v)|(k.as_str(),v)));
    } else if let Some(arr)=parts.and_then(Value::as_array) {
        rows.extend(arr.iter().map(|v|("",v)));
    }
    report["parts_entries"]=json!(rows.len());
    let mut shapes: BTreeMap<String,usize>=BTreeMap::new();
    let mut invalid_ids=0usize;
    for (key,row) in rows {
        let id_ok=key.strip_prefix("pid").is_some_and(|id|validate_id(id).is_ok());
        if !id_ok { invalid_ids+=1; }
        let Some(p)=row.as_object() else {
            *shapes.entry(format!("row:{}",value_kind(Some(row)))).or_default()+=1;
            continue;
        };
        let mut shape=Vec::new();
        for field in ["PartNumber","Manufacturer","Description","Symbol","Have3D","Image3D","Footprint","Version","PartID","ID"] {
            let v=p.get(field);
            let k=if field=="Have3D" || field=="Symbol" {flag_shape(v)}else{value_kind(v)};
            shape.push(format!("{field}={k}"));
        }
        *shapes.entry(shape.join("; ")).or_default()+=1;
    }
    report["non_pid_keys"]=json!(invalid_ids);
    report["row_shapes"]=json!(shapes);
    report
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
    fn search_current_live_shape_seven_rows() {
        let mut parts = serde_json::Map::new();
        for n in 1..=7 {
            let ecad = n <= 5;
            let model_3d = n <= 4;
            parts.insert(format!("opaque-{n}"), serde_json::json!({
                "PartID": n + 100, "PartNumber": "NE555DR",
                "Manufacturer": "Example", "Description": "Synthetic",
                "Symbol": if ecad { Some("symbol") } else { None },
                "Have3D": if model_3d { 1 } else { 0 },
                "Footprint": if ecad { Some("footprint") } else { None },
                "Image3D": if model_3d { Some("image") } else { None },
            }));
        }
        let body = serde_json::to_vec(&serde_json::json!({"PartCount":7,"Parts":parts})).unwrap();
        let rows = parse_search(&body,"NE555DR",true).unwrap();
        assert_eq!(rows.iter().map(|p|p.id.as_str()).collect::<Vec<_>>(),["101","102","103","104","105","106","107"]);
        assert_eq!(rows.iter().filter(|p|p.ecad && p.model_3d).count(),4);
        assert_eq!(rows.iter().filter(|p|p.ecad && !p.model_3d).count(),1);
        assert_eq!(rows.iter().filter(|p|!p.ecad && !p.model_3d).count(),2);
    }
    #[test]
    fn current_and_legacy_id_validation() {
        use serde_json::json;
        let id = |key: &str, v: Value| search_part_id(key,v.as_object().unwrap());
        assert_eq!(id("opaque",json!({"PartID":123})),Ok("123".to_owned()));
        assert_eq!(id("opaque",json!({"PartID":"123"})),Ok("123".to_owned()));
        assert_eq!(id("pid123",json!({})),Ok("123".to_owned()));
        assert_eq!(id("pid123",json!({"PartID":123})),Ok("123".to_owned()));
        assert_eq!(id("pid123",json!({"PartID":124})),Err(Error::Format));
        assert_eq!(id("opaque",json!({})),Err(Error::Format));
        for v in [json!(null),json!(false),json!(-1),json!(0),json!(1.5),json!("123/456"),json!("18446744073709551616")] {
            assert_eq!(id("opaque",json!({"PartID":v})),Err(Error::Format));
            assert_eq!(id("pid123",json!({"PartID":v})),Err(Error::Format));
        }
    }
    #[test]
    fn search_diagnostic_redacts_remote_values() {
        let body=br#"{"PartCount":1,"Parts":{"pid123":{"PartNumber":"secret-mpn","Manufacturer":"secret-maker","Symbol":true,"Have3D":"Yes","Description":"secret-text","Image3D":"https://secret-url"}},"secret-key":"secret-value"}"#;
        let d=search_diagnostic(body);
        let output=d.to_string();
        assert_eq!(d["parts_entries"],1);
        assert!(output.contains("Symbol=bool:true"));
        assert!(output.contains("Have3D=string:other"));
        assert_eq!(d["parser_result"]["ok"],false);
        for secret in ["secret-mpn","secret-maker","secret-text","secret-url","secret-key","secret-value","pid123"] {
            assert!(!output.contains(secret));
        }
    }
    #[test]
    fn search_diagnostic_handles_non_json_and_bom() {
        assert_eq!(search_diagnostic(b"<html>secret</html>")["body_kind"],"markup");
        assert!(!search_diagnostic(b"<html>secret</html>").to_string().contains("secret"));
        assert_eq!(search_diagnostic(b"\xef\xbb\xbf{\"PartCount\":0}")["utf8_bom"],true);
        assert_eq!(search_diagnostic(b"{\"PartCount\":0}")["parser_result"]["ok"],true);
        assert_eq!(search_diagnostic(b"[]")["root_type"],"array");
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
