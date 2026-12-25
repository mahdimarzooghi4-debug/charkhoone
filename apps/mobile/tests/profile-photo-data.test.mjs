import assert from "node:assert/strict";
import test from "node:test";
import { PROFILE_PHOTO_MAX_BYTES,profilePhotoByteCount,profilePhotoMime } from "../src/api/profilePhotoData.ts";
test("profile photo exact byte cap (no base64 approximation)",()=>{
 assert.equal(PROFILE_PHOTO_MAX_BYTES,500000);
 assert.equal(profilePhotoByteCount(Buffer.alloc(500000).toString("base64")),500000);
 assert.equal(profilePhotoByteCount(Buffer.alloc(500001).toString("base64")),500001);
 assert.equal(profilePhotoByteCount("not base64"),null);
 assert.equal(profilePhotoMime("image/svg+xml","file:///image.svg"),null);
 assert.equal(profilePhotoMime(undefined,"file:///image.JPG"),"image/jpeg");
});
