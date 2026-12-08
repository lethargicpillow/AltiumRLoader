//! Provider selection and independent results. No implicit credential sharing.
use crate::{easyeda, samacsys, snapmagic};
use serde::Serialize;

#[derive(Debug, Copy, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Source { SamacSys, EasyEda, SnapMagic }
pub const ALL: [Source; 3] = [Source::SamacSys, Source::EasyEda, Source::SnapMagic];

pub fn selection(value: &str) -> Result<Vec<Source>, &'static str> {
    if value == "all" { return Ok(ALL.to_vec()); }
    let mut out = Vec::new();
    for v in value.split(',') {
        let source = match v.trim() {
            "samacsys" => Source::SamacSys,
            "easyeda" => Source::EasyEda,
            "snapmagic" => Source::SnapMagic,
            _ => return Err("select samacsys, easyeda, snapmagic, comma-separated sources, or all"),
        };
        if !out.contains(&source) { out.push(source); }
    }
    Ok(out)
}
#[derive(Debug, Serialize)]
pub struct Hit {
    pub source: Source,
    pub id: String,
    pub mpn: String,
    pub manufacturer: String,
    pub description: String,
    pub package: Option<String>,
    pub ecad: Option<bool>,
    pub model_3d: Option<bool>,
    #[serde(skip_serializing_if="Option::is_none")]
    pub image_3d_url: Option<String>,
}
#[derive(Debug, Serialize)]
pub struct ResultGroup {
    pub source: Source,
    pub items: Vec<Hit>,
    pub total: Option<u64>,
    pub error: Option<String>,
}
impl ResultGroup {
    fn failed(source: Source, error: impl ToString) -> Self {
        Self { source, items: vec![], total: None, error: Some(error.to_string()) }
    }
}
async fn samacsys_search(keyword: &str, account: Option<&samacsys::Credentials>) -> ResultGroup {
    let Some(c) = account else { return ResultGroup::failed(Source::SamacSys, "login required"); };
    let p = match samacsys::Provider::new() { Ok(p) => p, Err(e) => return ResultGroup::failed(Source::SamacSys,e) };
    match p.search(c, keyword, false).await {
        Ok(rows) => ResultGroup { source: Source::SamacSys, total: Some(rows.len() as u64), error: None,
            items: rows.into_iter().map(|r| Hit { source: Source::SamacSys, id:r.id, mpn:r.mpn, manufacturer:r.manufacturer, description:r.description, package:None, ecad:Some(r.ecad), model_3d:Some(r.model_3d), image_3d_url:r.image_3d_url }).collect() },
        Err(e) => ResultGroup::failed(Source::SamacSys,e),
    }
}
async fn easyeda_search(keyword: &str) -> ResultGroup {
    let p = match easyeda::Provider::new() { Ok(p) => p, Err(e) => return ResultGroup::failed(Source::EasyEda,e) };
    match p.search(keyword,1,20).await {
        Ok(page) => ResultGroup { source: Source::EasyEda,total:Some(page.total),error:None,
            items:page.items.into_iter().map(|r| Hit { source:Source::EasyEda,id:r.id,mpn:r.mpn,manufacturer:r.manufacturer,description:r.description,package:Some(r.package),ecad:r.has_library,model_3d:None, image_3d_url:None }).collect() },
        Err(e) => ResultGroup::failed(Source::EasyEda,e),
    }
}
async fn snapmagic_search(keyword: &str) -> ResultGroup {
    let p = match snapmagic::Provider::new() { Ok(p) => p, Err(e) => return ResultGroup::failed(Source::SnapMagic,e) };
    match p.search(keyword).await {
        Ok(rows) => ResultGroup { source:Source::SnapMagic,total:None,error:None,
            items:rows.into_iter().map(|r| Hit { source:Source::SnapMagic,id:r.id,mpn:r.mpn,
                manufacturer:r.manufacturer,description:r.description,package:r.package,
                ecad:match (r.symbol,r.footprint) {
                    (Some(true),Some(true)) => Some(true),
                    (Some(false),_) | (_,Some(false)) => Some(false),
                    _ => None,
                },model_3d:r.model_3d, image_3d_url:None }).collect() },
        Err(e) => ResultGroup::failed(Source::SnapMagic,e),
    }
}
pub async fn search(sources: &[Source], keyword: &str, account: Option<&samacsys::Credentials>) -> Vec<ResultGroup> {
    let (s,e,m) = tokio::join!(
        async { if sources.contains(&Source::SamacSys) { Some(samacsys_search(keyword,account).await) } else { None } },
        async { if sources.contains(&Source::EasyEda) { Some(easyeda_search(keyword).await) } else { None } },
        async { if sources.contains(&Source::SnapMagic) { Some(snapmagic_search(keyword).await) } else { None } }
    );
    [s,e,m].into_iter().flatten().collect()
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test] fn select_sources() {
        assert_eq!(selection("all").unwrap(),ALL);
        assert_eq!(selection("easyeda,easyeda").unwrap(),vec![Source::EasyEda]);
        assert_eq!(selection("snapmagic,easyeda").unwrap(),vec![Source::SnapMagic,Source::EasyEda]);
        assert!(selection("all,easyeda").is_err());
        assert!(selection("").is_err());
    }
    #[tokio::test] async fn missing_account_is_per_source() {
        let r = search(&[Source::SamacSys],"NE555",None).await;
        assert_eq!(r.len(),1);
        assert_eq!(r[0].error.as_deref(),Some("login required"));
    }
}
