import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { readFileSync, readdirSync } from "node:fs";
import { dirname, join, relative } from "node:path";
import { fileURLToPath } from "node:url";
import {
  ACCOUNT_SCREEN_NAMES, SIGN_IN_SCREEN_NAMES, LEGAL_SCREEN_NAMES, COMMON_SCREEN_NAMES,
  navigationAccess,
} from "../src/auth/navigationPolicy.ts";

// Use the installed/pinned Expo Router's real route discovery and StackRouter,
// not a hand-built stand-in for Android navigation.
const require = createRequire(import.meta.url);
const { getRoutes } = require("expo-router/build/getRoutes");
const { StackRouter, StackActions } = require("expo-router/build/react-navigation/routers/StackRouter");
const app = fileURLToPath(new URL("../app/", import.meta.url));
function files(dir) {
  return readdirSync(dir, { withFileTypes: true }).flatMap(entry => {
    const path = join(dir, entry.name);
    return entry.isDirectory() ? files(path) : /\.(tsx|ts)$/.test(path) ? [path] : [];
  });
}
function names(status, preview = false) {
  const access = navigationAccess(status, preview);
  return [
    ...(access.account ? ACCOUNT_SCREEN_NAMES : []),
    ...(access.signIn ? SIGN_IN_SCREEN_NAMES : []),
    ...(access.legal ? LEGAL_SCREEN_NAMES : []),
    ...COMMON_SCREEN_NAMES,
  ];
}
const options = (status, preview=false) => ({
  routeNames: names(status,preview), routeParamList: {}, routeGetIdList: {}, routeKeyChanges: [],
});
const router = StackRouter({});
const active = state => state.routes[state.index].name;
const change = (state, status, preview=false) => router.getStateForRouteNamesChange(state, options(status,preview));
const act = (state, action, status, preview=false) => router.getStateForAction(state,action,options(status,preview));
const home = "(tenant)/home", login = "(auth)/login", account = "(shared)/profile", signOut = "(shared)/sign-out";

test("every actual Expo root route is explicitly classified; no customer screen is auto-registered unguarded", () => {
  const context = () => ({default: function DummyScreen() {}});
  context.keys = () => files(app).map(path => "./" + relative(app,path).replaceAll("\\","/"));
  const actual = getRoutes(context,{ignoreEntryPoints:true,importMode:"lazy"}).children
    .filter(r=>!r.generated && r.route !== "_sitemap" && r.route !== "+not-found").map(r=>r.route).sort();
  const listed = [...ACCOUNT_SCREEN_NAMES,...SIGN_IN_SCREEN_NAMES,...LEGAL_SCREEN_NAMES,...COMMON_SCREEN_NAMES];
  assert.equal(new Set(listed).size,listed.length);
  assert.deepEqual(actual,listed.sort());
  for (const route of actual) {
    if (/^\((tenant|owner|shared)\)\//.test(route)) assert(ACCOUNT_SCREEN_NAMES.includes(route),route);
  }
  const root = readFileSync(join(app,"_layout.tsx"),"utf8");
  for (const [guard, list] of [["account","ACCOUNT_SCREEN_NAMES"],["signIn","SIGN_IN_SCREEN_NAMES"],["legal","LEGAL_SCREEN_NAMES"]]) {
    assert.match(root,new RegExp(`<Stack\\.Protected guard=\\{access\\.${guard}\\}>\\s*\\{${list}\\.map\\(name => <Stack\\.Screen key=\\{name\\} name=\\{name\\} \/>\\)\\}\\s*<\\/Stack\\.Protected>`));
  }
  assert.match(root,/navigationAccess\(status, preview\)/);
  assert.match(root,/function LiveNavigator\(\)\s*\{\s*const \{ status \} = useMobileAuth\(\);/);
  const signOutSource=readFileSync(join(app,"(shared)/sign-out.tsx"),"utf8");
  assert.match(signOutSource,/await signOut\(\)/);
  assert.doesNotMatch(signOutSource,/router\.replace\(/);
});

test("customer logout purges all prior and preloaded protected routes; hardware Back cannot resurrect home", () => {
  let state=router.getInitialState(options("authenticated"));
  assert.equal(active(state),home);
  state=act(state,StackActions.push(account),"authenticated");
  state=act(state,StackActions.push("(shared)/contracts"),"authenticated");
  state=act(state,StackActions.push(signOut),"authenticated");
  state=act(state,{type:"PRELOAD",payload:{name:"(tenant)/payments"}},"authenticated");
  assert.equal(active(state),signOut);
  assert(state.routes.some(r=>r.name===home));
  assert(state.preloadedRoutes.some(r=>r.name==="(tenant)/payments"));
  const loggedOut=change(state,"unauthenticated");
  assert.deepEqual(loggedOut.routes.map(r=>r.name),[login]);
  assert.deepEqual(loggedOut.preloadedRoutes,[]);
  assert.equal(act(loggedOut,{type:"GO_BACK"},"unauthenticated"),null);
  for (const name of ACCOUNT_SCREEN_NAMES) {
    assert.equal(act(loggedOut,StackActions.push(name),"unauthenticated"),null,name);
    assert.equal(act(loggedOut,{type:"NAVIGATE",payload:{name}},"unauthenticated"),null,name);
  }
  // A fresh login uses a fresh home route, without underlay from the old account.
  const fresh=change(loggedOut,"authenticated");
  assert.equal(active(fresh),home);
  assert.equal(fresh.routes.length,1);
  assert.notEqual(fresh.routes[0].key,state.routes[0].key);
  assert.equal(act(fresh,{type:"GO_BACK"},"authenticated"),null);
});

test("cold protected links and terminal auth failure fail closed; legal and callback remain public while restoring", () => {
  for (const status of ["loading","unauthenticated","config-error"]) {
    const state=router.getRehydratedState({stale:true,routes:[{name:home},{name:account}]},options(status));
    assert.deepEqual(state.routes.map(r=>r.name),[login],status);
    assert(names(status).includes("auth/callback"));
    assert(names(status).includes("legal/terms"));
    assert(!names(status).includes(home));
  }
  const old=router.getInitialState(options("authenticated"));
  assert.equal(active(change(old,"config-error")),login);
  let state=router.getInitialState(options("loading"));
  state=act(state,StackActions.push("legal/terms"),"loading");
  assert.equal(active(change(state,"unauthenticated")),"legal/terms");
  state=act(state,{type:"GO_BACK"},"loading");
  assert.equal(active(state),login);
  state=act(state,StackActions.push("auth/callback"),"loading");
  const success=change(state,"authenticated");
  assert.deepEqual(success.routes.map(r=>r.name),[home]);
  const legal=act(success,StackActions.push("legal/privacy"),"authenticated");
  assert.equal(active(act(legal,{type:"GO_BACK"},"authenticated")),home);
});

test("explicit preview has no registered live account, sign-in or legal routes", () => {
  assert.deepEqual(names("authenticated",true),["preview","index"]);
  const demo=router.getInitialState(options("unauthenticated",true));
  assert.equal(active(demo),"preview");
  for (const name of [...ACCOUNT_SCREEN_NAMES,...SIGN_IN_SCREEN_NAMES,...LEGAL_SCREEN_NAMES])
    assert.equal(act(demo,StackActions.push(name),"unauthenticated",true),null,name);
});
