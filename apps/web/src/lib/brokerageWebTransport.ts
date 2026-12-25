export function brokerageAuthorization(ingress:boolean,development:boolean,authorization:string|null,forwarded:string|null):string|null {
  const value=ingress?(forwarded&&/^[A-Za-z0-9._-]+$/.test(forwarded)&&forwarded.length<=16384?`Bearer ${forwarded}`:null):development?authorization:null;
  return value&&/^Bearer [A-Za-z0-9._-]+$/.test(value)&&value.length<=16391?value:null;
}
export function brokerageApiOrigin(raw:string|undefined,ingress:boolean,development:boolean):URL|null{
  let u:URL;try{u=new URL(raw??"")}catch{return null}
  if(u.username||u.password||u.search||u.hash||u.pathname!=="/")return null;
  return u.protocol==="https:"||(ingress&&u.origin==="http://api:8080")||(development&&u.protocol==="http:"&&["localhost","127.0.0.1"].includes(u.hostname))?u:null;
}
