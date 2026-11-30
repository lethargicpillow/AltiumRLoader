//! Windows-only credential storage. No disk or mock fallback.
use crate::samacsys::Credentials;
use keyring::Entry;
use serde::{Deserialize, Serialize};
use zeroize::Zeroizing;

#[derive(Debug, thiserror::Error)]
#[error("Windows Credential Manager operation failed")]
pub struct VaultError;

fn entry() -> Result<Entry, VaultError> {
    Entry::new("AltiumRLoader/SamacSys", "account").map_err(|_| VaultError)
}
#[derive(Serialize)]
struct StoredRef<'a> {
    email: &'a str,
    password: &'a str,
}
#[derive(Deserialize)]
struct Stored {
    email: String,
    password: String,
}
pub fn save(c: &Credentials) -> Result<(), VaultError> {
    let data = Zeroizing::new(serde_json::to_string(&StoredRef {
        email: c.email(), password: c.password(),
    }).map_err(|_| VaultError)?);
    entry()?.set_password(data.as_str()).map_err(|_| VaultError)
}
pub fn load() -> Result<Option<Credentials>, VaultError> {
    let data = match entry()?.get_password() {
        Ok(s) => Zeroizing::new(s),
        Err(keyring::Error::NoEntry) => return Ok(None),
        Err(_) => return Err(VaultError),
    };
    let stored: Stored = serde_json::from_str(data.as_str()).map_err(|_| VaultError)?;
    Credentials::new(stored.email, stored.password).map(Some).map_err(|_| VaultError)
}
pub fn delete() -> Result<(), VaultError> {
    match entry()?.delete_credential() {
        Ok(()) | Err(keyring::Error::NoEntry) => Ok(()),
        Err(_) => Err(VaultError),
    }
}
