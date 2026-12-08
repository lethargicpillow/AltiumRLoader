//! Local CB diagnostic; no network, credentials or Altium installation needed.
use std::{io::Read, path::Path};
use altiumrloader_core::cb;
fn run()->Result<(),Box<dyn std::error::Error>>{
    let args:Vec<_>=std::env::args_os().skip(1).collect();
    if args.len()!=1 {return Err("Usage: cb-inspect PATH_TO_CB".into());}
    let mut data=Vec::new();
    std::fs::File::open(Path::new(&args[0]))?.take(8*1024*1024+1).read_to_end(&mut data)?;
    let model=cb::parse(&data)?;
    println!("{}",serde_json::to_string_pretty(&model)?);
    Ok(())
}
fn main(){
    if let Err(e)=run(){eprintln!("{e}");std::process::exit(1);}
}
