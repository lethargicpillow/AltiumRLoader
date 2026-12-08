//! Typed SamacSys CB decoder. No Altium calls, filesystem access or script execution.
//! PCB geometry and STEP translation are in mm; symbol geometry in mil.
//! Raw schematic stroke width is preserved (legacy SDK used eSmall).
use serde::Serialize;
use std::collections::BTreeSet;

const MAX_BYTES: usize = 8*1024*1024;
const MAX_LINES: usize = 100_000;
const MAX_LINE: usize = 65_536;
type Check<T> = Result<T, &'static str>;

#[derive(Debug, thiserror::Error, PartialEq, Eq)]
#[error("CB line {line}: {reason}")]
pub struct Error { pub line: usize, pub reason: &'static str }

#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct Model {
    pub schema_version: u32,
    pub source_name: String,
    pub footprint: Footprint,
    pub symbol: Symbol,
    pub mapping: Mapping,
}

#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct Footprint {
    pub name: String,
    pub description: String,
    pub primitives: Vec<PcbPrimitive>,
    pub step: Option<Step>,
}
#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct Symbol {
    pub name: String,
    pub description: String,
    pub designator: String,
    pub primitives: Vec<SymbolPrimitive>,
}
#[derive(Debug, Clone, Copy, Serialize, PartialEq, Eq)]
#[serde(rename_all="snake_case")]
pub enum PadShape { Rectangular, Rounded, RoundedRectangular }
#[derive(Debug, Clone, Copy, Serialize, PartialEq, Eq)]
#[serde(rename_all="snake_case")]
pub enum Mount { Smd, ThroughHole }
#[derive(Debug, Clone, Copy, Serialize, PartialEq, Eq)]
#[serde(rename_all="snake_case")]
pub enum PcbLayer { Courtyard, Assembly, Silkscreen }
#[derive(Debug, Clone, Copy, Serialize, PartialEq, Eq)]
#[serde(rename_all="snake_case")]
pub enum Side { Left, Right, Top, Bottom }
#[derive(Debug, Clone, Copy, Serialize, PartialEq, Eq)]
#[serde(rename_all="snake_case")]
pub enum Ink { Black, Blue, FilledRectangle }
#[derive(Debug, Clone, Serialize, PartialEq)]
#[serde(tag="kind",rename_all="snake_case")]
pub enum PcbPrimitive {
    Pad { mount: Mount, shape: PadShape, at_mm: [f64;2], size_mm: [f64;2],
        hole_mm: f64, name: String, plated: bool, rotation_deg: f64 },
    Line { layer: PcbLayer, from_mm: [f64;2], to_mm: [f64;2], width_mm: f64 },
    Circle { layer: PcbLayer, center_mm: [f64;2], radius_mm: f64, width_mm: f64 },
    Arc { layer: PcbLayer, center_mm: [f64;2], radius_mm: f64,
        start_deg: f64, end_deg: f64, width_mm: f64 },
}
#[derive(Debug, Clone, Serialize, PartialEq)]
#[serde(tag="kind",rename_all="snake_case")]
pub enum SymbolPrimitive {
    Pin { side: Side, at_mil: [f64;2], designator: String, name: String,
        length_mil: f64, electrical_type: u8, show_name: bool },
    Line { ink: Ink, from_mil: [f64;2], to_mil: [f64;2], source_width: f64 },
    Rectangle { ink: Ink, from_mil: [f64;2], to_mil: [f64;2], source_width: f64 },
    Circle { ink: Ink, center_mil: [f64;2], radius_mil: f64, source_width: f64 },
    Arc { ink: Ink, center_mil: [f64;2], start_deg: f64, end_deg: f64,
        radius_mil: f64, source_width: f64 },
    Parameter { name: String, value: String },
}
#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct Step {
    /// Metadata only. A future importer must use its validated local artifact,
    /// never concatenate this provider-supplied name into a filesystem path.
    pub source_name: String,
    pub rotation_deg: [f64;3],
    pub translation_mm: [f64;3],
}
#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct PinMap { pub pin: String, pub pad: String }
#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct Mapping {
    pub footprint_name: String,
    pub pairs: Vec<PinMap>,
    pub source_mapping: String,
}

fn fields<const N: usize>(s: &str) -> Check<[&str;N]> {
    let v: Vec<&str> = s.split(", ").collect();
    v.try_into().map_err(|_| "wrong number of arguments")
}
fn split(s: &str) -> Check<(&str,&str)> {
    s.split_once(", ").ok_or("missing argument separator")
}
fn name(s: &str) -> Check<String> {
    let s=s.trim();
    if s.is_empty() || s.len()>1024 || s.chars().any(char::is_control) { Err("invalid name") }
    else { Ok(s.to_owned()) }
}
fn number(s: &str, max: f64) -> Check<f64> {
    let v: f64=s.trim().parse().map_err(|_|"invalid numeric argument")?;
    if v.is_finite() && v.abs()<=max { Ok(v) } else { Err("numeric argument out of bounds") }
}
fn positive(s: &str, max: f64) -> Check<f64> {
    let v=number(s,max)?;
    if v>0.0 { Ok(v) } else { Err("nonpositive dimension") }
}
fn nonnegative(s: &str, max: f64) -> Check<f64> {
    let v=number(s,max)?;
    if v>=0.0 { Ok(v) } else { Err("negative dimension") }
}
fn mm(s: &str)->Check<f64>{number(s,2000.0)}
fn mil(s: &str)->Check<f64>{number(s,100_000.0)}
fn angle(s: &str)->Check<f64>{number(s,360_000.0)}
fn boolean(s: &str)->Check<bool>{
    match s.trim() {"0"=>Ok(false),"1"=>Ok(true),_=>Err("invalid boolean argument")}
}
fn mm_pair(a:&str,b:&str)->Check<[f64;2]>{Ok([mm(a)?,mm(b)?])}
fn mil_pair(a:&str,b:&str)->Check<[f64;2]>{Ok([mil(a)?,mil(b)?])}
fn pad(mount:Mount,shape:PadShape,s:&str)->Check<PcbPrimitive>{
    let [x,y,w,h,hole,n,plated,rot]=fields(s)?;
    let hole_mm=nonnegative(hole,2000.0)?;
    if (mount==Mount::Smd && hole_mm!=0.0) || (mount==Mount::ThroughHole && hole_mm==0.0) {
        return Err("hole incompatible with pad mount type");
    }
    Ok(PcbPrimitive::Pad{mount,shape,at_mm:mm_pair(x,y)?,size_mm:[positive(w,2000.0)?,positive(h,2000.0)?],
        hole_mm,name:name(n)?,plated:boolean(plated)?,rotation_deg:angle(rot)?})
}
fn pcb_line(layer:PcbLayer,s:&str)->Check<PcbPrimitive>{
    let [x,y,x2,y2,w]=fields(s)?;
    Ok(PcbPrimitive::Line{layer,from_mm:mm_pair(x,y)?,to_mm:mm_pair(x2,y2)?,width_mm:positive(w,2000.0)?})
}
fn pcb_circle(layer:PcbLayer,s:&str)->Check<PcbPrimitive>{
    let [x,y,r,w]=fields(s)?;
    Ok(PcbPrimitive::Circle{layer,center_mm:mm_pair(x,y)?,radius_mm:positive(r,2000.0)?,width_mm:positive(w,2000.0)?})
}
fn pcb_arc(layer:PcbLayer,s:&str)->Check<PcbPrimitive>{
    let [x,y,r,a,b,w]=fields(s)?;
    Ok(PcbPrimitive::Arc{layer,center_mm:mm_pair(x,y)?,radius_mm:positive(r,2000.0)?,start_deg:angle(a)?,end_deg:angle(b)?,width_mm:positive(w,2000.0)?})
}
fn step(s:&str)->Check<Step>{
    let [file,rx,ry,rz,x,y,z]=fields(s)?;
    let source_name=name(file)?;
    let lower=source_name.to_ascii_lowercase();
    if source_name.contains(['/', '\\', ':']) || !(lower.ends_with(".stp") || lower.ends_with(".step")) {
        return Err("invalid STEP basename");
    }
    Ok(Step{source_name,rotation_deg:[angle(rx)?,angle(ry)?,angle(rz)?],translation_mm:[mm(x)?,mm(y)?,mm(z)?]})
}
fn pin(side:Side,s:&str)->Check<SymbolPrimitive>{
    let [x,y,d,n,len,e,show]=fields(s)?;
    let electrical_type: u8=e.trim().parse().map_err(|_|"invalid electrical type")?;
    if electrical_type>7 {return Err("unknown electrical type");}
    Ok(SymbolPrimitive::Pin{side,at_mil:mil_pair(x,y)?,designator:name(d)?,name:n.to_owned(),
        length_mil:positive(len,100_000.0)?,electrical_type,show_name:boolean(show)?})
}
fn symbol_line(ink:Ink,s:&str,rectangle:bool)->Check<SymbolPrimitive>{
    let [x,y,x2,y2,w]=fields(s)?;
    let from_mil=mil_pair(x,y)?; let to_mil=mil_pair(x2,y2)?;
    let source_width=nonnegative(w,100_000.0)?;
    if rectangle {Ok(SymbolPrimitive::Rectangle{ink,from_mil,to_mil,source_width})}
    else {Ok(SymbolPrimitive::Line{ink,from_mil,to_mil,source_width})}
}
fn symbol_circle(ink:Ink,s:&str)->Check<SymbolPrimitive>{
    let [x,y,r,w]=fields(s)?;
    Ok(SymbolPrimitive::Circle{ink,center_mil:mil_pair(x,y)?,radius_mil:positive(r,100_000.0)?,source_width:nonnegative(w,100_000.0)?})
}
fn symbol_arc(ink:Ink,s:&str)->Check<SymbolPrimitive>{
    // Unlike PCB arcs, the symbol wire order is x,y,start,end,radius,width.
    let [x,y,a,b,r,w]=fields(s)?;
    Ok(SymbolPrimitive::Arc{ink,center_mil:mil_pair(x,y)?,start_deg:angle(a)?,end_deg:angle(b)?,
        radius_mil:positive(r,100_000.0)?,source_width:nonnegative(w,100_000.0)?})
}
fn mapping(s:&str)->Check<Mapping>{
    let (f,raw)=split(s)?;
    let mut pairs=Vec::new();
    for token in raw.split(',') {
        let t=token.trim().strip_prefix('(').and_then(|s|s.strip_suffix(')')).ok_or("invalid pin map entry")?;
        let (p,a)=t.split_once(':').ok_or("invalid pin map entry")?;
        if p.contains(['(',')',':']) || a.contains(['(',')',':']) {return Err("invalid pin map entry");}
        pairs.push(PinMap{pin:name(p)?,pad:name(a)?});
    }
    if pairs.is_empty(){return Err("empty pin map");}
    Ok(Mapping{footprint_name:name(f)?,pairs,source_mapping:raw.to_owned()})
}
fn pcb_primitive(op:&str,s:&str)->Option<Check<PcbPrimitive>>{
    use Mount::*; use PadShape::*; use PcbLayer::*;
    Some(match op {
        "CreateRectangularSMD"=>pad(Smd,Rectangular,s),
        "CreateRoundedRectangularSMD"=>pad(Smd,RoundedRectangular,s),
        "CreateRoundedSMD"=>pad(Smd,Rounded,s),
        "CreateRoundedPTH"=>pad(ThroughHole,Rounded,s),
        "CreateRectangularPTH"=>pad(ThroughHole,Rectangular,s),
        "CreateCourtyardLine"=>pcb_line(Courtyard,s),
        "CreateAssemblyLine"=>pcb_line(Assembly,s),
        "CreateSilkscreenLine"=>pcb_line(Silkscreen,s),
        "CreateCourtyardCircle"=>pcb_circle(Courtyard,s),
        "CreateAssemblyCircle"=>pcb_circle(Assembly,s),
        "CreateSilkscreenCircle"=>pcb_circle(Silkscreen,s),
        "CreateAssemblyArc"=>pcb_arc(Assembly,s),
        "CreateSilkscreenArc"=>pcb_arc(Silkscreen,s),
        _=>return None,
    })
}
fn symbol_primitive(op:&str,s:&str)->Option<Check<SymbolPrimitive>>{
    use Ink::*; use Side::*;
    Some(match op{
        "CreateLeftPin"=>pin(Left,s),
        "CreateRightPin"=>pin(Right,s),
        "CreateTopPin"=>pin(Top,s),
        "CreateBottomPin"=>pin(Bottom,s),
        "DrawLine"=>symbol_line(Black,s,false),
        "DrawLine2"=>symbol_line(Blue,s,false),
        "DrawRectangle"=>symbol_line(FilledRectangle,s,true),
        "DrawCircle"=>symbol_circle(Black,s),
        "DrawCircle2"=>symbol_circle(Blue,s),
        "DrawArc"=>symbol_arc(Black,s),
        "DrawArc2"=>symbol_arc(Blue,s),
        "AddParameter"=>(||{let (n,value)=split(s)?; Ok(SymbolPrimitive::Parameter{name:name(n)?,value:value.to_owned()})})(),
        _=>return None,
    })
}

pub fn parse(input:&[u8])->Result<Model,Error>{
    let err=|line,reason|Error{line,reason};
    if input.len()>MAX_BYTES {return Err(err(0,"CB exceeds byte limit"));}
    let text=std::str::from_utf8(input).map_err(|_|err(0,"CB is not UTF-8"))?;
    let text=text.strip_prefix('\u{feff}').unwrap_or(text);
    let mut lines=text.lines().enumerate();
    let (_,head)=lines.next().ok_or_else(||err(1,"missing header"))?;
    let source_name=name(head).map_err(|e|err(1,e))?;
    let mut fp:Option<Footprint>=None;
    let mut sym:Option<Symbol>=None;
    let mut map:Option<Mapping>=None;
    let mut map_line=1;
    let mut last_line=1;
    for (index,line) in lines{
        let n=index+1; last_line=n;
        if n>MAX_LINES || line.len()>MAX_LINE {return Err(err(n,"CB line limit exceeded"));}
        if line.trim().is_empty(){continue;}
        if line.chars().any(|c|c.is_control() && c!='\t') {return Err(err(n,"control character"));}
        let result:Check<()>=(||{
            if map.is_some(){return Err("command after footprint assignment");}
            let (op,args)=split(line)?;
            match op{
                "CreateFootprintInLib"=>{
                    if fp.is_some() || sym.is_some(){return Err("multiple or misplaced footprint declarations");}
                    let (n,d)=split(args)?;
                    fp=Some(Footprint{name:name(n)?,description:d.to_owned(),primitives:Vec::new(),step:None});
                }
                "AssignSTEPmodel"=>{
                    if sym.is_some(){return Err("STEP command after symbol");}
                    let f=fp.as_mut().ok_or("STEP command before footprint")?;
                    if f.step.is_some(){return Err("multiple STEP assignments");}
                    f.step=Some(step(args)?);
                }
                "CreateComponentInLib"=>{
                    if fp.is_none() || sym.is_some(){return Err("multiple or misplaced symbol declarations");}
                    let (n,tail)=split(args)?;
                    let (d,designator)=tail.rsplit_once(", ").ok_or("missing component designator")?;
                    sym=Some(Symbol{name:name(n)?,description:d.to_owned(),designator:name(designator)?,primitives:Vec::new()});
                }
                "AssignFootprint"=>{
                    if sym.is_none(){return Err("mapping before symbol");}
                    map=Some(mapping(args)?); map_line=n;
                }
                _=>{
                    if let Some(p)=pcb_primitive(op,args){
                        if sym.is_some(){return Err("PCB command after symbol");}
                        fp.as_mut().ok_or("PCB command before footprint")?.primitives.push(p?);
                    }else if let Some(p)=symbol_primitive(op,args){
                        sym.as_mut().ok_or("symbol command before declaration")?.primitives.push(p?);
                    }else{return Err("unsupported CB command");}
                }
            }
            Ok(())
        })();
        result.map_err(|e|err(n,e))?;
    }
    let footprint=fp.ok_or_else(||err(last_line,"missing footprint"))?;
    let symbol=sym.ok_or_else(||err(last_line,"missing symbol"))?;
    let mapping=map.ok_or_else(||err(last_line,"missing footprint mapping"))?;
    if footprint.name!=mapping.footprint_name{return Err(err(map_line,"footprint mapping target mismatch"));}
    let pads:BTreeSet<&str>=footprint.primitives.iter().filter_map(|p|match p{
        PcbPrimitive::Pad{name,..}=>Some(name.as_str()),_=>None,
    }).collect();
    let pins:BTreeSet<&str>=symbol.primitives.iter().filter_map(|p|match p{
        SymbolPrimitive::Pin{designator,..}=>Some(designator.as_str()),_=>None,
    }).collect();
    if pads.is_empty() || pins.is_empty(){return Err(err(map_line,"no pads or pins"));}
    for m in &mapping.pairs{
        if !pins.contains(m.pin.as_str()) || !pads.contains(m.pad.as_str()){
            return Err(err(map_line,"mapping references unknown pin or pad"));
        }
    }
    // Duplicate pad names (e.g. split thermal pads) are not rejected.
    // Mechanical pads can be unmapped. Do not invent missing pin connections.
    Ok(Model{schema_version:1,source_name,footprint,symbol,mapping})
}

#[cfg(test)]
mod tests{
    use super::*;
    const ALL:&str=concat!(
        "Synthetic\n",
        "CreateFootprintInLib, FP, test\n",
        "CreateRectangularSMD, -1, 0, 1, 2, 0, A1, 0, 90\n",
        "CreateRoundedRectangularSMD, 1, 0, 1, 2, 0, A2, 0, 0\n",
        "CreateRoundedSMD, 2, 0, 1, 1, 0, A3, 0, 0\n",
        "CreateRoundedPTH, 0, 1, 1, 1, 0.5, A4, 1, 0\n",
        "CreateRectangularPTH, 0, -1, 1, 1, 0.5, A5, 1, 0\n",
        "CreateCourtyardLine, -1, 2, 3, 2, 0.05\n",
        "CreateAssemblyLine, 0, 2, 2, 2, 0.1\n",
        "CreateSilkscreenLine, 0, 3, 2, 3, 0.2\n",
        "CreateCourtyardCircle, 1, 1, 1, 0.05\n",
        "CreateAssemblyCircle, 1, 1, 1, 0.1\n",
        "CreateSilkscreenCircle, 1, 1, 1, 0.2\n",
        "CreateAssemblyArc, 1, 2, 3, 45, 90, 0.1\n",
        "CreateSilkscreenArc, 1, 2, 3, 45, 90, 0.2\n",
        "AssignSTEPmodel, synthetic.stp, 90, 0, -90, 1.2, -3.4, 0.23000000417232513\n",
        "CreateComponentInLib, SYM, description, with comma, U?\n",
        "CreateLeftPin, 200, 0, 1, IN, 200, 0, 1\n",
        "CreateRightPin, 500, 0, 2, OUT, 200, 2, 1\n",
        "CreateTopPin, 300, 100, 3, VCC, 100, 7, 1\n",
        "CreateBottomPin, 300, -100, 4, GND, 100, 7, 0\n",
        "DrawLine, 200, 100, 500, 100, 0.1\n",
        "DrawLine2, 200, 0, 500, 0, 0.2\n",
        "DrawRectangle, 200, 100, 500, -100, 0.1\n",
        "DrawCircle, 300, 0, 25, 0.1\n",
        "DrawCircle2, 300, 0, 30, 0.1\n",
        "DrawArc, 350, 0, 10, 70, 50, 0.1\n",
        "DrawArc2, 350, 0, 20, 90, 70, 0.1\n",
        "AddParameter, Description, first, second, third\n",
        "AssignFootprint, FP, (1:A1),(2:A2),(3:A3),(4:A4)\n"
    );
    #[test] fn all_29_commands(){
        let m=parse(ALL.as_bytes()).unwrap();
        assert_eq!(ALL.lines().count()-1,29);
        assert_eq!(m.footprint.primitives.len(),13);
        assert_eq!(m.symbol.primitives.len(),12);
        assert_eq!(m.symbol.description,"description, with comma");
        assert_eq!(m.mapping.pairs[1].pad,"A2");
        assert_eq!(m.footprint.step.as_ref().unwrap().translation_mm[2],0.23000000417232513);
        assert!(matches!(&m.footprint.primitives[0],PcbPrimitive::Pad{rotation_deg,..} if *rotation_deg==90.0));
        assert!(matches!(&m.footprint.primitives[11],PcbPrimitive::Arc{radius_mm,start_deg,end_deg,..} if (*radius_mm,*start_deg,*end_deg)==(3.0,45.0,90.0)));
        assert!(matches!(&m.symbol.primitives[9],SymbolPrimitive::Arc{radius_mil,start_deg,end_deg,..} if (*radius_mil,*start_deg,*end_deg)==(50.0,10.0,70.0)));
        assert!(matches!(&m.symbol.primitives[11],SymbolPrimitive::Parameter{value,..} if value=="first, second, third"));
    }
    #[test] fn no_step_and_crlf(){
        let s=ALL.lines().filter(|l|!l.starts_with("AssignSTEPmodel")).collect::<Vec<_>>().join("\r\n");
        let s=format!("\u{feff}{s}");
        assert!(parse(s.as_bytes()).unwrap().footprint.step.is_none());
    }
    #[test] fn malformed_commands_fail_closed(){
        for (old,new) in [
            ("CreateRectangularSMD","Unknown"),
            ("-1, 0, 1, 2, 0, A1, 0, 90","NaN, 0, 1, 2, 0, A1, 0, 90"),
            ("-1, 0, 1, 2, 0, A1, 0, 90","-1, 0, 1, 2, 0, A1, 2, 90"),
            ("synthetic.stp","../synthetic.stp"),
            ("(1:A1)","(1:missing)"),
            ("(2:A2)","(999:A2)"),
            ("AssignFootprint, FP,","AssignFootprint, OTHER,"),
            ("CreateLeftPin, 200, 0, 1, IN, 200, 0, 1","CreateLeftPin, 200, 0, 1, IN, 200, 99, 1"),
        ]{
            assert!(parse(ALL.replace(old,new).as_bytes()).is_err(),"negative case {old}");
        }
        let reordered=ALL.replace("CreateFootprintInLib, FP, test\n","");
        assert!(parse(reordered.as_bytes()).is_err());
        assert!(parse(format!("{ALL}DrawLine, 0, 0, 1, 1, 0.1\n").as_bytes()).is_err());
    }
}
