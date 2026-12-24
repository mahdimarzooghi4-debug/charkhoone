#!/usr/bin/env python3
"""Read-only, bounded observation of an existing customer session on the Docker host.
No token, cookie, identity, raw header, URL query or packet bytes are printed/written.
Requires root/authorized tcpdump. Only the exact Charkhoone internal TCP pairs are
captured through an in-memory pipe. JWT claim booleans are NOT validation evidence.
"""
import base64
import collections
import hashlib
import ipaddress
import json
import os
import re
import select
import shutil
import struct
import subprocess
import time

NAMES = ("charkhoone-release-customer-auth-1", "charkhoone-release-web-1", "charkhoone-release-api-1",
         "charkhoone-release-nginx-1")
EXPECTED_ISSUER = "https://auth.char-khoone.ir/realms/charkhoone"
MAX_HEADER = 32768
DEADLINE = 60

def inspect(name):
    result = subprocess.run(["docker", "inspect", "--format", "{{json .NetworkSettings.Networks}}", name],
                            capture_output=True, check=True, text=True, timeout=5)
    return json.loads(result.stdout)

def unique_pair(a, b):
    pairs = []
    for network in a.keys() & b.keys():
        x, y = a[network].get("IPAddress"), b[network].get("IPAddress")
        if x and y:
            pairs.append((str(ipaddress.IPv4Address(x)), str(ipaddress.IPv4Address(y))))
    if len(pairs) != 1:
        raise ValueError("ambiguous network")
    return pairs[0]

def jwt_flags(token):
    try:
        sections = token.split(b".")
        if len(sections) != 3 or len(sections[1]) > MAX_HEADER:
            return {"JWT_SHAPE": False}
        claims = json.loads(base64.urlsafe_b64decode(sections[1] + b"=" * (-len(sections[1]) % 4)))
        if not isinstance(claims, dict):
            return {"JWT_SHAPE": False}
        aud = claims.get("aud")
        audiences = aud if isinstance(aud, list) else [aud]
        exp = claims.get("exp")
        return {"JWT_SHAPE": True, "AUDIENCE_OK": "charkhoone-api" in audiences,
                "BRIDGE_AUDIENCE_PRESENT": "charkhoone-otp-bridge" in audiences,
                "ISSUER_OK": claims.get("iss") == EXPECTED_ISSUER,
                "WEB_CLIENT_OK": claims.get("azp") == "charkhoone-customer-web",
                "EXP_NOT_PAST": isinstance(exp, (int, float)) and exp > time.time(),
                "SUB_PRESENT": bool(claims.get("sub"))}
    except (ValueError, TypeError, UnicodeError):
        return {"JWT_SHAPE": False}

def header_map(header):
    return {k.lower(): v.strip() for line in header.split(b"\r\n")[1:]
            if b":" in line for k, v in [line.split(b":", 1)]}

def packet_ipv4(packet):
    # Explicit Linux cooked capture v1; never infer or parse other link types.
    if len(packet) < 56 or packet[14:16] != b"\x08\x00":
        return None
    data = packet[16:]
    ihl = (data[0] & 15) * 4
    if data[0] >> 4 != 4 or ihl < 20 or data[9] != 6 or len(data) < ihl + 20:
        return None
    total = min(struct.unpack_from("!H", data, 2)[0], len(data))
    src, dst = str(ipaddress.IPv4Address(data[12:16])), str(ipaddress.IPv4Address(data[16:20]))
    sport, dport, seq = struct.unpack_from("!HHI", data, ihl)
    thl = (data[ihl+12] >> 4) * 4
    if thl < 20 or ihl + thl > total:
        return None
    return (src, sport, dst, dport), seq, data[ihl+thl:total]

def read_exact(fd, length, deadline):
    out = bytearray()
    while len(out) < length:
        left = deadline - time.monotonic()
        if left <= 0 or not select.select([fd], [], [], left)[0]:
            return None
        chunk = os.read(fd, length-len(out))
        if not chunk:
            return None
        out.extend(chunk)
    return bytes(out)

def observe(proxy, web_in, web_out, api, nginx_proxy, proxy_nginx, nginx_web, web_nginx):
    bpf = (f"tcp and ((host {proxy} and host {web_in} and port 3000) or "
           f"(host {web_out} and host {api} and port 8080) or "
           f"(host {nginx_proxy} and host {proxy_nginx} and port 4180) or "
           f"(host {nginx_web} and host {web_nginx} and port 3000))")
    proc = subprocess.Popen(["tcpdump", "-i", "any", "-y", "LINUX_SLL", "-U", "-s", "65535",
                             "-c", "5000", "-w", "-", bpf], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    stats = collections.Counter()
    seen = set()
    streams = {}
    pending = collections.defaultdict(collections.deque)
    deadline = time.monotonic() + DEADLINE
    try:
        fd = proc.stdout.fileno()
        global_header = read_exact(fd, 24, deadline)
        if not global_header:
            print("OBSERVATION_UNAVAILABLE"); return
        endian = "<" if global_header[:4] in (b"\xd4\xc3\xb2\xa1", b"\x4d\x3c\xb2\xa1") else ">"
        if struct.unpack_from(endian+"I",global_header,20)[0] != 113:
            print("CAPTURE_LINK_TYPE_UNSUPPORTED"); return
        print("READY: open /user/home in the existing authenticated browser now; no new OTP needed if session persists.", flush=True)
        for _ in range(5000):
            rec = read_exact(fd, 16, deadline)
            if not rec:
                break
            caplen = struct.unpack_from(endian+"I",rec,8)[0]
            if caplen > 65535:
                break
            pkt = read_exact(fd,caplen,deadline)
            if pkt is None:
                break
            stats["CAPTURE_PACKETS"] += 1
            parsed = packet_ipv4(pkt)
            if parsed is None:
                continue
            key, seq, payload = parsed
            if not payload:
                continue
            stats["PAYLOAD_PACKETS"] += 1
            if len(streams) >= 128 and key not in streams:
                continue
            old_seq, buf = streams.get(key,(seq,b""))
            if seq < old_seq:
                overlap = old_seq-seq
                if overlap >= len(payload):
                    continue
                payload = payload[overlap:]
                seq = old_seq
            elif seq != old_seq:
                buf = b""
            # Limit collection to an in-progress HTTP header and discard body bytes.
            if not buf and not re.match(rb"^(?:GET |POST |PUT |PATCH |DELETE |HEAD |OPTIONS |HTTP/1\.[01] )",payload):
                streams[key]=(seq+len(payload),b""); continue
            buf += payload
            end = buf.find(b"\r\n\r\n")
            if end < 0:
                streams[key]=(seq+len(payload),buf if len(buf)<MAX_HEADER else b""); continue
            header = buf[:end]
            streams[key]=(seq+len(payload),b"")
            first = header.split(b"\r\n",1)[0].split(b" ")
            if len(first)<3:
                continue
            src,sport,dst,dport=key
            if first[0]==b"GET" and first[1].split(b"?",1)[0]==b"/user/home":
                if src==nginx_proxy and dst==proxy_nginx and dport==4180:
                    stats["NGINX_HOME_TO_PROXY"] += 1
                if src==nginx_web and dst==web_nginx and dport==3000:
                    stats["NGINX_HOME_DIRECT_WEB"] += 1
            if src==proxy and dst==web_in and dport==3000 and first[0]==b"GET" and first[1].split(b"?",1)[0]==b"/user/home":
                stats["WEB_HOME_REQUEST"] += 1
                token=header_map(header).get(b"x-forwarded-access-token",b"")
                stats["WEB_TOKEN_PRESENT"] += bool(token)
                if token:
                    seen.add(hashlib.sha256(token).digest())
                    for flag,value in jwt_flags(token).items():
                        stats["WEB_"+flag+("_YES" if value else "_NO")] += 1
            if src==web_out and dst==api and dport==8080 and not first[0].startswith(b"HTTP/"):
                is_target=first[0]==b"GET" and first[1].split(b"?",1)[0]==b"/api/v1/mobile/bootstrap"
                pending[key].append(is_target)
                if is_target:
                    stats["BOOTSTRAP_REQUEST"] += 1
                    auth=header_map(header).get(b"authorization",b"")
                    token=auth[7:].strip() if auth.lower().startswith(b"bearer ") else b""
                    stats["BOOTSTRAP_BEARER_PRESENT"] += bool(token)
                    stats["SAME_TOKEN_AS_PROXY"] += bool(token and hashlib.sha256(token).digest() in seen)
            if src==api and dst==web_out and sport==8080 and first[0].startswith(b"HTTP/"):
                original=(dst,dport,src,sport)
                if pending[original]:
                    target=pending[original].popleft()
                    if target:
                        status=first[1]
                        stats["BOOTSTRAP_HTTP_"+(status.decode("ascii") if re.fullmatch(rb"[1-5][0-9]{2}",status) else "OTHER")] += 1
        for key in ["CAPTURE_PACKETS","PAYLOAD_PACKETS","NGINX_HOME_TO_PROXY","NGINX_HOME_DIRECT_WEB","WEB_HOME_REQUEST","WEB_TOKEN_PRESENT","BOOTSTRAP_REQUEST","BOOTSTRAP_BEARER_PRESENT","SAME_TOKEN_AS_PROXY"]:
            print(f"{key}={stats.pop(key,0)}")
        for key,value in sorted(stats.items()):
            print(f"{key}={value}")
        print("DONE: claim flags are unverified observations; actual API HTTP status is authoritative.")
    finally:
        proc.terminate()
        try: proc.wait(timeout=3)
        except subprocess.TimeoutExpired: proc.kill(); proc.wait()

def main():
    if not shutil.which("tcpdump"):
        print("TCPDUMP_NOT_INSTALLED: no packages installed, no service changed.");return
    try:
        a,w,b,n=map(inspect,NAMES)
        proxy,web_in=unique_pair(a,w)
        web_out,api=unique_pair(w,b)
        nginx_proxy,proxy_nginx=unique_pair(n,a)
        # Web and nginx can share two networks. Pick the actual default API-side
        # address; retain only a pair that uses that exact network.
        common=[(x,y) for net in n.keys() & w.keys()
                for x,y in [(n[net].get("IPAddress"),w[net].get("IPAddress"))] if x and y==web_out]
        if len(common)!=1: raise ValueError("ambiguous nginx/web network")
        nginx_web,web_nginx=map(lambda x:str(ipaddress.IPv4Address(x)),common[0])
        observe(proxy,web_in,web_out,api,nginx_proxy,proxy_nginx,nginx_web,web_nginx)
    except (OSError,ValueError,KeyError,subprocess.SubprocessError):
        print("OBSERVATION_UNAVAILABLE: no raw data printed.")

if __name__ == "__main__":
    main()
