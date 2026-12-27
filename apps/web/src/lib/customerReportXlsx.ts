export type ReportKind="contracts"|"finance"|"personnel"|"partner"|"admin";
export type CustomerReport={kind:ReportKind;title:string;scope:string;headers:string[];rows:string[][]};
// Values are explicit inline strings; only safe exact whole-rial amounts are numeric cells. Never formulas.
const xml=(v:string)=>v.replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f\ufffe\uffff]/g,"").replace(/&/g,"&amp;").replace(/</g,"&lt;").replace(/>/g,"&gt;").replace(/\"/g,"&quot;").replace(/'/g,"&apos;");
const encoder=new TextEncoder();
const concat=(parts:Uint8Array[])=>{const out=new Uint8Array(parts.reduce((n,p)=>n+p.length,0));let at=0;for(const p of parts){out.set(p,at);at+=p.length;}return out;};
function crc32(data:Uint8Array){let value=0xffffffff;for(const b of data){value^=b;for(let i=0;i<8;i++)value=(value>>>1)^((value&1)?0xedb88320:0);}return (value^0xffffffff)>>>0;}
function zip(files:Record<string,string>):Uint8Array<ArrayBuffer>{
 const locals:Uint8Array[]=[],directory:Uint8Array[]=[];let offset=0;
 for(const [path,content] of Object.entries(files)){
  const name=encoder.encode(path),data=encoder.encode(content),crc=crc32(data);const local=new Uint8Array(30),l=new DataView(local.buffer);
  l.setUint32(0,0x04034b50,true);l.setUint16(4,20,true);l.setUint16(6,0x800,true);l.setUint16(12,0x21,true);l.setUint32(14,crc,true);l.setUint32(18,data.length,true);l.setUint32(22,data.length,true);l.setUint16(26,name.length,true);
  const central=new Uint8Array(46),c=new DataView(central.buffer);c.setUint32(0,0x02014b50,true);c.setUint16(4,20,true);c.setUint16(6,20,true);c.setUint16(8,0x800,true);c.setUint16(14,0x21,true);c.setUint32(16,crc,true);c.setUint32(20,data.length,true);c.setUint32(24,data.length,true);c.setUint16(28,name.length,true);c.setUint32(42,offset,true);
  locals.push(local,name,data);directory.push(central,name);offset+=local.length+name.length+data.length;
 }
 const dir=concat(directory);const end=new Uint8Array(22),e=new DataView(end.buffer);e.setUint32(0,0x06054b50,true);e.setUint16(8,Object.keys(files).length,true);e.setUint16(10,Object.keys(files).length,true);e.setUint32(12,dir.length,true);e.setUint32(16,offset,true);return concat([...locals,dir,end]);
}
const ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
const rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
export const reportDisclaimer="گزارش اطلاعات قابل دسترسی حساب؛ سند رسمی قرارداد، رسید پرداخت یا تأیید تسویه نیست.";
export function createCustomerReportXlsx(report:CustomerReport,generatedAt:string):Uint8Array<ArrayBuffer>{
 // The caller supplies only the rows already displayed after subject-bound server filtering.
 if(report.headers.length>26||report.rows.length>(["personnel","partner","admin"].includes(report.kind)?10000:50)||report.rows.some(x=>x.length!==report.headers.length))throw Error("Invalid bounded report");
 const content=[[report.title],[report.scope],[`زمان تهیه: ${generatedAt}`],[reportDisclaimer],report.headers,...report.rows];
 const cells=content.map((row,i)=>`<row r="${i+1}">${row.map((v,j)=>{
  const ref=`${String.fromCharCode(65+j)}${i+1}`;
  // Excel sums normal whole-rial columns without converting IDs or large/decimal values.
  const wholeRial=i>=5&&report.headers[j].endsWith("(ریال)")&&/^-?(0|[1-9]\d{0,14})$/.test(v);
  return wholeRial?`<c r="${ref}"><v>${v}</v></c>`:`<c r="${ref}" t="inlineStr"><is><t xml:space="preserve">${xml(v)}</t></is></c>`;
 }).join("")}</row>`).join("");
 return zip({
  "[Content_Types].xml":`<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>`,
  "_rels/.rels":`<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="${rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>`,
  "xl/workbook.xml":`<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="${ns}" xmlns:r="${rel}"><sheets><sheet name="گزارش" sheetId="1" r:id="rId1"/></sheets></workbook>`,
  "xl/_rels/workbook.xml.rels":`<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="${rel}/worksheet" Target="worksheets/sheet1.xml"/></Relationships>`,
  "xl/worksheets/sheet1.xml":`<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="${ns}"><sheetViews><sheetView rightToLeft="1" workbookViewId="0"/></sheetViews><cols><col min="1" max="2" width="40" customWidth="1"/><col min="3" max="${report.headers.length}" width="25" customWidth="1"/></cols><sheetData>${cells}</sheetData><autoFilter ref="A5:${String.fromCharCode(64+report.headers.length)}${5+report.rows.length}"/></worksheet>`
 });
}
