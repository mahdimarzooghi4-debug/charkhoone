export const PROFILE_PHOTO_MAX_BYTES=500_000;
export function profilePhotoByteCount(base64:string):number|null {
 if(base64.length===0||base64.length%4!==0||! /^[A-Za-z0-9+/]+={0,2}$/.test(base64))return null;
 return base64.length/4*3-(base64.endsWith("==")?2:base64.endsWith("=")?1:0);
}
export function profilePhotoMime(mime:string|undefined,uri:string):"image/jpeg"|"image/png"|"image/webp"|null {
 if(mime==="image/jpeg"||mime==="image/png"||mime==="image/webp")return mime;
 if(mime&&mime!=="application/octet-stream")return null;
 const extension=uri.split(/[?#]/)[0].toLowerCase();
 return /\.jpe?g$/.test(extension)?"image/jpeg":extension.endsWith(".png")?"image/png":extension.endsWith(".webp")?"image/webp":null;
}
