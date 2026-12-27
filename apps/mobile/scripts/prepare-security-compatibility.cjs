/*
 * The Expo 57 parent of query-string 7.1.3 expects the old CommonJS decoder.
 * Use the upstream fixed decoder (0.5.1) via an explicit ESM default bridge,
 * preserving the old query-string plus handling. Do not edit package versions
 * or hide scanner findings. Reject unexpected parent bytes and dependencies.
 */
"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const crypto = require("node:crypto");
const { createRequire } = require("node:module");
const { pathToFileURL } = require("node:url");
const queryFile = require.resolve("query-string");
const queryRequire = createRequire(queryFile);
const digest = text => crypto.createHash("sha256").update(text).digest("hex");
const expectedOriginal = "caa3f2c8b45dfe1e91db22ae10743af68de8d96f26515132bb52485ec0f037fa";
const oldLine = "const decodeComponent = require('decode-uri-component');";
const replacement = "const decodeUriComponent = require('decode-uri-component').default;\nconst decodeComponent = value => decodeUriComponent(value.replace(/\\+/g, ' '));";
const packageFile = path.join(path.dirname(queryFile), "package.json");
assert.equal(JSON.parse(fs.readFileSync(packageFile, "utf8")).version, "7.1.3");
const decoderFile = queryRequire.resolve("decode-uri-component");
assert.equal(JSON.parse(fs.readFileSync(path.join(path.dirname(decoderFile), "package.json"), "utf8")).version, "0.5.1");
function bridge(file, originalHash, oldSource, newSource) {
  const source = fs.readFileSync(file, "utf8");
  if (digest(source) === originalHash) {
    assert.equal(source.split(oldSource).length, 2);
    fs.writeFileSync(file, source.replace(oldSource, newSource));
  } else {
    assert.equal(source.split(newSource).length, 2);
    assert.equal(digest(source.replace(newSource, oldSource)), originalHash,
      "Unexpected parent source; review the explicit security bridge");
  }
}
bridge(queryFile, expectedOriginal, oldLine, replacement);

// Test the actual parent path, including malformed percent runs. No fallback to
// the old decoder, and no double-decoding of supplied values.
const q = require(queryFile);
assert.equal(q.parse("name=%D9%85%D9%87%D8%AF%DB%8C").name, "مهدی");
assert.equal(q.parse("name=ali+reza").name, "ali reza");
assert.equal(q.parse("name=%2B").name, "+");
assert.equal(q.parse("name=%2520").name, "%20");
assert.equal(q.parse("value=%E0%A4%A").value, "%E0%A4%A");
const malformed = "%FF".repeat(12000);
assert.equal(q.parse("value=" + malformed).value, malformed);

// css-select@5's default adapter must continue to work with the fixed domutils.
const cssFile = require.resolve("css-select");
const cssRequire = createRequire(cssFile);
// Domutils 4 no longer re-exports isTag; css-select 5 uses the function
// from its existing domhandler dependency. Bridge both CJS and ESM entrypoints.
assert.equal(JSON.parse(fs.readFileSync(path.join(path.dirname(cssFile), "../package.json"), "utf8")).version, "5.2.2");
const domFile = cssRequire.resolve("domutils");
assert.equal(JSON.parse(fs.readFileSync(path.join(path.dirname(domFile), "../package.json"), "utf8")).version, "4.1.0");
bridge(cssFile, "7a99d5f6dd568fa44ed04761fd2165e4c36ac67587f052000bb742b264b6845f",
  'var DomUtils = __importStar(require("domutils"));',
  'var DomUtils = Object.assign({}, __importStar(require("domutils")), { isTag: require("domhandler").isTag });');
bridge(path.join(path.dirname(cssFile), "esm/index.js"),
  "5c3f9861f525cdd1b3108d586b4a310e43ffb258d85fc6d689e86577e82f24fa",
  'import * as DomUtils from "domutils";',
  'import * as FixedDomUtils from "domutils";\nimport { isTag } from "domhandler";\nconst DomUtils = {...FixedDomUtils, isTag};');
const css = require(cssFile);
const dom = cssRequire("domutils");
const parent = {type: "tag", name: "svg", attribs: {}, parent: null, children: []};
const child = {type: "tag", name: "path", attribs: {class: "accent"}, parent, children: [], prev: null, next: null};
parent.children.push(child);
assert.equal(cssRequire("domhandler").isTag(child), true);
assert.equal(dom.getAttributeValue(child, "class"), "accent");
assert.deepEqual(css.selectAll("svg > path.accent", [parent]), [child]);
assert.deepEqual(dom.removeSubsets([parent, child, child]), [parent]);

// These are Expo CLI's concrete Zod entry points (not the legacy v3 namespace).
const expoRequire = createRequire(require.resolve("expo/package.json"));
const cliPackage = expoRequire.resolve("@expo/cli/package.json");
const cliDir = path.dirname(cliPackage);
const cliRequire = createRequire(cliPackage);
assert.equal(JSON.parse(fs.readFileSync(cliRequire.resolve("zod/package.json"), "utf8")).version, "4.6.6");
const { PluginSchema, DevToolsPluginOutputSchema } = require(path.join(cliDir, "build/src/start/server/DevToolsPlugin.schema.js"));
const { createMCPDevToolsExtensionSchema } = require(path.join(cliDir, "build/src/start/server/createMCPDevToolsExtensionSchema.js"));
const plugin = {packageName:"example", packageRoot:"/tmp/example", cliExtensions:{description:"Example",entryPoint:"index.js",commands:[{name:"inspect",title:"Inspect",environments:["mcp"],parameters:[{name:"id",type:"text"}]}]}};
assert.equal(PluginSchema.safeParse(plugin).success, true);
assert.equal(PluginSchema.safeParse({...plugin, packageName:""}).success, false);
assert.equal(DevToolsPluginOutputSchema.safeParse([{type:"text",text:"ok",level:"info"}]).success, true);
assert.equal(DevToolsPluginOutputSchema.safeParse([{type:"image",url:"not-url"}]).success, false);
const schema = createMCPDevToolsExtensionSchema(plugin);
assert.equal(schema.safeParse({command:"inspect", id:"42"}).success, true);
assert.equal(schema.safeParse({command:"inspect", unexpected:"value"}).success, false);
(async () => {
  const esmFile = path.join(path.dirname(cssFile), "esm/index.js");
  const esmCss = await import(pathToFileURL(esmFile).href);
  assert.deepEqual(esmCss.default("svg > path.accent", [parent]), [child]);
  console.log("MOBILE_SECURITY_COMPATIBILITY_OK");
})().catch(error => { console.error(error); process.exitCode = 1; });
