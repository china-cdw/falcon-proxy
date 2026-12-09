'use strict';
const http = require('http');
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const os = require('os');
const net = require('net');
// 系统命令一律用绝对路径，避免程序从共享目录/U盘运行时被同目录同名程序劫持
const SYS_DIR = process.env.WINDIR ? path.join(process.env.WINDIR, 'System32') : 'C:\\Windows\\System32';
const CURL_EXE = path.join(SYS_DIR, 'curl.exe');
const REG_EXE = path.join(SYS_DIR, 'reg.exe');
const PS_EXE = path.join(process.env.WINDIR ? process.env.WINDIR : 'C:\\Windows', 'System32\\WindowsPowerShell', 'v1.0', 'powershell.exe');
const { execFile } = require('child_process');
// curl 的 --noproxy '*' 会把 -x 一起压掉（变成不走任何代理的直连），而 curl 自己不报错。
// 于是所有「必须走本地代理」的请求都悄悄变成了直连：测速测出来的是本机带宽、
// 出口 IP 显示成用户自己的 ISP、探活永远 204（一键自救和自检永远报正常，代理挂了也发现不了）。
// 走代理时换成一个不可能匹配的主机名：既保住 -x，也顶掉环境变量里可能存在的 no_proxy。
const noproxyFor = via => (via ? '0' : '*');

const DIR = path.resolve(__dirname, '..');
const PANEL = path.join(DIR, 'panel');
const PORT = 10830, HOST = '127.0.0.1';
const MIXED_PORT = 10820;
const CTL_PORT = 10821;
const SPEED_PORT = 10840;
const NODES_FILE = path.join(PANEL, 'nodes.json');
try { fs.mkdirSync(path.join(DIR, 'logs'), { recursive: true }); } catch (e) {}
const STATE = path.join(PANEL, 'state.json');
const RES = path.join(PANEL, 'results.json');
const CFG = path.join(DIR, 'config.yaml');
const BAK = CFG + '.bak', BAK2 = CFG + '.bak2';
const LOG = path.join(PANEL, 'server.log');
const TOKENF = path.join(PANEL, 'token.txt');
const SECRETF = path.join(PANEL, 'secret.txt');
const EXE = path.join(DIR, 'mihomo-windows-amd64.exe');
const SPEED_URL = 'https://hnd-jp-ping.vultr.com/vultr.com.100MB.bin';
const TEST_URL = 'https://www.gstatic.com/generate_204';
// 走代理口（MIXED_PORT）的探测必须命中和用户真实流量同一条线：MATCH → 出口 → 主出口。
// 以前混用了 www.gstatic.com，而分流规则把 gstatic 指到「登录出口」，
// 于是主出口坏掉时探测仍然成功，heal 会报「网络本来是通的」并放弃修复。
const HEAL_URLS = ['https://cp.cloudflare.com/generate_204', 'https://www.cloudflare.com/cdn-cgi/trace', 'https://1.1.1.1/cdn-cgi/trace'];
const G_STREAM = '流媒体', G_MAIN = '主出口', G_POOL = '并发池', G_LOGIN = '登录出口', G_LOGINPOOL = '登录池', G_TEST = '测速出口', G_OUT = '出口';

function log(s) {
  try {
    // 轮转：保留 3 代；先清理最旧一代，避免占用时整段失败
    try {
      if (fs.existsSync(LOG) && fs.statSync(LOG).size > 2097152) {
        try { fs.unlinkSync(LOG + '.3'); } catch (e) {}
        try { fs.renameSync(LOG + '.2', LOG + '.3'); } catch (e) {}
        try { fs.renameSync(LOG + '.1', LOG + '.2'); } catch (e) {}
        fs.renameSync(LOG, LOG + '.1');
      }
    } catch (e) { /* 轮转失败不影响写日志 */ }
    fs.appendFileSync(LOG, new Date().toISOString() + ' ' + s + '\n');
  } catch (e) { /* 目录只读时无法写日志，保持服务可用 */ }
}
function readJson(p, def) { try { return JSON.parse(fs.readFileSync(p, 'utf8')); } catch (e) { return def; } }
function writeAtomic(p, s) { const t = p + '.tmp'; fs.writeFileSync(t, s); fs.renameSync(t, p); }
// 收紧敏感文件权限：默认继承的 ACL 会让同机其他认证用户读取令牌与节点凭据
function currentUser() {
  try { return require('child_process').execFileSync(path.join(SYS_DIR, 'whoami.exe'), [], { encoding: 'utf8', windowsHide: true, timeout: 8000 }).trim(); }
  catch (e) { return (process.env.USERDOMAIN || '') + '\\' + (process.env.USERNAME || ''); }
}
function lockFile(f) {
  try {
    if (!fs.existsSync(f)) return;
    const u = currentUser();
    if (!u) return;
    require('child_process').execFileSync(path.join(SYS_DIR, 'icacls.exe'), [f, '/inheritance:r', '/grant:r', u + ':F'],
      { stdio: 'ignore', windowsHide: true, timeout: 10000 });
  } catch (e) { /* 权限收紧失败不应影响服务启动 */ }
}
// 错误信息里可能夹带完整订阅地址，脱敏后再展示/落盘
function safeErr(s) {
  return String(s || '').slice(0, 120).replace(/https?:\/\/[^\s"'<>]+/gi, m => maskSub(m));
}
function ensureToken(f, bytes) {
  try { const t = fs.readFileSync(f, 'utf8').trim(); if (t) { lockFile(f); return t; } } catch (e) {}
  const t = crypto.randomBytes(bytes).toString('hex');
  writeAtomic(f, t);
  lockFile(f);
  return t;
}
const TOKEN = ensureToken(TOKENF, 16);
const SECRET = ensureToken(SECRETF, 16);

let NODES = readJson(NODES_FILE, []);
if (!Array.isArray(NODES)) NODES = [];
let busy = false;
let busySince = 0;
let opGen = 0;
function staleBusy() {
  if (busy && Date.now() - busySince > 600000) {
    log('busy watchdog reset after 600s');
    busy = false;
    try {
      applying = false;
      // 直接 length=0 清空队列会让排队的请求永远收不到回调，对应的 HTTP 连接就一直挂着不返回。
      // 先把队列搬走再逐个回调失败，调用方才能正常收尾（回调里可能再次入队，所以必须先搬空）。
      const aq = applyQueue.splice(0, applyQueue.length);
      const sq = speedQ.splice(0, speedQ.length);
      speedBusy = false;
      fillStop();
      aq.forEach(j => { try { j.cb({ ok: false, error: '操作超过 10 分钟仍未结束，已被中止，请重试' }); } catch (e) {} });
      sq.forEach(j => { try { j.cb({ error: 'aborted' }); } catch (e) {} });
    } catch (e) { log('staleBusy reset partial: ' + e.message); }
  }
}
function beginOp() { staleBusy(); if (busy) { return 0; } busy = true; busySince = Date.now(); opGen++; return opGen; }
function touchOp(gen) { if (busy && (!gen || gen === opGen)) { busySince = Date.now(); } }
function endOp(gen) { if (gen && gen !== opGen) { log('endOp ignored for stale gen=' + gen + ' cur=' + opGen); return; } busy = false; }

function pubNode(n) { return { name: n.name, label: n.label, entry: n.entry, type: n.type, manual: !!n.manual, hasLink: !!n.link }; }
function allNames() { return NODES.map(n => n.name); }
const INDEPENDENT = {};
NODES.forEach(n => { if (n.type === 'hysteria2' || n.entry === 'direct') INDEPENDENT[n.name] = true; });
function validName(nm) { return NODES.some(n => n.name === nm); }

function readState() {
  const s = readJson(STATE, null);
  const head = (s && s.head && typeof s.head === 'object' && !Array.isArray(s.head)) ? s.head : {};
  const mode = (s && (s.mode === 'global' || s.mode === 'direct')) ? s.mode : 'rule';
  const tun = !!(s && s.tun);
  const lan = !!(s && s.allowLan);
  // 存过的节点名如果全部失效（比如订阅换了一批、节点被删），不能返回空数组：
  // buildConfig 拿到空 sel 会直接返回 null，之后每次应用都报「空选择」，只能靠自动择优救。
  // 退回默认节点，让面板至少是可用的。
  if (s && Array.isArray(s.selected) && s.selected.length) {
    const keep = s.selected.filter(validName);
    if (keep.length) return { selected: keep, head: head, mode: mode, tun: tun, allowLan: lan };
  }
  return { selected: NODES.filter(n => n.defaultOn).map(n => n.name), head: head, mode: mode, tun: tun, allowLan: lan };
}
function saveState(sel, head, mode, tun) {
  let h = head, m = mode, t = tun;
  if (!h) { try { h = readState().head || {}; } catch (e) { h = {}; } }
  if (!m) { try { m = readState().mode || 'rule'; } catch (e) { m = 'rule'; } }
  if (t === undefined || t === null) { try { t = readState().tun; } catch (e) { t = false; } }
  let lan = 4 in arguments ? arguments[4] : undefined;
  if (lan === undefined || lan === null) { try { lan = readState().allowLan; } catch (e) { lan = false; } }
  writeAtomic(STATE, JSON.stringify({ selected: sel, head: h, mode: m, tun: !!t, allowLan: !!lan }, null, 2));
}
function stateMode() { try { return readState().mode || 'rule'; } catch (e) { return 'rule'; } }
const RULESF = path.join(PANEL, 'rules.json');
const RULE_TYPES = ['DOMAIN-SUFFIX', 'DOMAIN', 'DOMAIN-KEYWORD', 'IP-CIDR', 'GEOIP', 'PROCESS-NAME', 'PROCESS-PATH', 'DST-PORT'];
function ruleTargets() { return [G_STREAM, G_MAIN, G_POOL, G_LOGIN, G_OUT, 'DIRECT', 'REJECT']; }
function validRule(r) {
  if (!r || RULE_TYPES.indexOf(String(r.type || '').toUpperCase()) < 0) return false;
  if (ruleTargets().indexOf(String(r.target || '')) < 0) return false;
  const v = String(r.value || '').trim();
  return v.length > 0 && v.length <= 200 && !/[,\r\n\t"'\\]/.test(v);
}
function readRules() {
  const a = readJson(RULESF, []);
  if (!Array.isArray(a)) return [];
  return a.filter(validRule).slice(0, 300);
}
function ruleLine(r) { return '  - ' + String(r.type).toUpperCase() + ',' + String(r.value).trim() + ',' + r.target; }
function ordered(list, h) { return (h && list.indexOf(h) >= 0) ? [h].concat(list.filter(x => x !== h)) : list; }
function readRes() { const o = readJson(RES, {}); return (o && typeof o === 'object' && !Array.isArray(o)) ? o : {}; }
function saveRes(o) { try { writeAtomic(RES, JSON.stringify(o, null, 2)); } catch (e) { log('saveRes failed: ' + e.message); } }

function hostQ(s) {
  const v = String(s == null ? '' : s).trim();
  if (!/^[A-Za-z0-9._:\-\[\]]{1,255}$/.test(v)) throw new Error('bad server field');
  return q(v);
}
function portQ(v) {
  const n = Number(v);
  if (!Number.isInteger(n) || n < 1 || n > 65535) throw new Error('bad port field');
  return String(n);
}
function q(s) { return '"' + String(s).replace(/[\r\n\t]/g, ' ').replace(/\\/g, '\\\\').replace(/"/g, '\\"') + '"'; }

/* ---------- 订阅导入（解析规则照搬 v2rayN：ServiceLib/Handler/Fmt/AnytlsFmt.cs、Hysteria2Fmt.cs、BaseFmt.ResolveUriQuery、ConfigDbHandler.AddBatchServers） ---------- */
const SUBFILE = path.join(PANEL, 'sub.json');
const SUBUA = 'v2rayN/7.25.6';
function readSub() {
  const o = readJson(SUBFILE, null) || {};
  let items = Array.isArray(o.items) ? o.items : [];
  if (!items.length && o.url) items = [{ id: 's1', url: o.url, name: '默认订阅', intervalH: 24, updated: Number(o.updated) || 0 }];
  items = items.filter(x => x && /^https?:\/\//i.test(String(x.url || ''))).map((x, i) => ({
    id: String(x.id || ('s' + (i + 1))), url: String(x.url), name: String(x.name || ('订阅 ' + (i + 1))),
    intervalH: Math.max(1, Math.min(720, Number(x.intervalH) || 24)), updated: Number(x.updated) || 0,
    lastTry: Number(x.lastTry) || 0, lastErr: String(x.lastErr || ''), enabled: x.enabled !== false
  }));
  return { items: items, names: Array.isArray(o.names) ? o.names : [], manual: Array.isArray(o.manual) ? o.manual : [],
    updated: Number(o.updated) || 0, info: o.info || null, url: items.length ? items[0].url : '' };
}
function saveSub(o) { writeAtomic(SUBFILE, JSON.stringify({ version: 2, items: o.items || [], names: o.names || [], manual: o.manual || [], updated: o.updated || 0, info: o.info || null }, null, 2)); }
// 判断当前进程是否有管理员权限（TUN 建虚拟网卡需要）
function isAdmin() {
  try {
    require('child_process').execFileSync(path.join(SYS_DIR, 'net.exe'), ['session'], { stdio: 'ignore', windowsHide: true, timeout: 8000 });
    return true; // net session 成功即表示是管理员
  } catch (e) { return false; }
}
function maskSub(u) {
  const s = String(u || '');
  try {
    const x = new URL(s);
    // 只保留协议+主机，path 与 query 可能含订阅密钥，一律不外泄
    return x.protocol + '//' + x.host + '/***';
  } catch (e) { return '<无效地址>'; }
}
// 把 IPv6 展开成 8 个 16 位组；含 :: 压缩、尾部内嵌 IPv4（::ffff:127.0.0.1）。无法解析返回 null
function expandV6(s) {
  let t = String(s || '').replace(/^\[|\]$/g, '').toLowerCase();
  const cut = t.lastIndexOf(':');
  if (cut >= 0 && t.slice(cut + 1).indexOf('.') >= 0) {
    const p = t.slice(cut + 1).split('.');
    if (p.length !== 4 || p.some(x => !/^\d{1,3}$/.test(x))) return null;
    const n = p.map(Number);
    if (n.some(x => x > 255)) return null;
    t = t.slice(0, cut + 1) + (((n[0] << 8) | n[1]).toString(16)) + ':' + (((n[2] << 8) | n[3]).toString(16));
  }
  const parts = t.split('::');
  if (parts.length > 2) return null;
  const head = parts[0] ? parts[0].split(':') : [];
  const tail = parts.length === 2 && parts[1] ? parts[1].split(':') : [];
  if (parts.length === 1 && head.length !== 8) return null;
  const fill = 8 - head.length - tail.length;
  if (fill < 0) return null;
  const groups = head.concat(new Array(fill).fill('0'), tail);
  if (groups.length !== 8) return null;
  const out = [];
  for (const g of groups) { if (!/^[0-9a-f]{1,4}$/.test(g)) return null; out.push(parseInt(g, 16)); }
  return out;
}
// 拒绝私网/回环/链路本地/元数据地址，防 SSRF
function isPrivateIP(ip) {
  let s = String(ip || '').replace(/^\[|\]$/g, '').toLowerCase();
  // IPv4 映射的 IPv6：取末段再判一次
  const m4 = /^::ffff:(\d+\.\d+\.\d+\.\d+)$/.exec(s);
  if (m4) s = m4[1];
  const v4 = net.isIP(s) === 4;
  const v6 = net.isIP(s) === 6;
  if (v4) return isPrivateV4(s.split('.').map(Number));
  if (v6) {
    if (s === '::1' || s === '::') return true;
    const head = parseInt(s.split(':')[0] || '0', 16) || 0;
    if ((head & 0xfe00) === 0xfc00) return true;   // fc00::/7 唯一本地地址
    if ((head & 0xffc0) === 0xfe80) return true;   // fe80::/10 链路本地
    // 末 32 位映射到 IPv4 的写法还有十六进制形式：::ffff:7f00:1、0:0:0:0:0:ffff:127.0.0.1、::7f00:1。
    // 上面的 head 取首组都是 0，全都会漏判成「公网」，等于 SSRF 防护有个洞。
    const g = expandV6(s);
    if (g && g[0] === 0 && g[1] === 0 && g[2] === 0 && g[3] === 0 && g[4] === 0 && (g[5] === 0xffff || g[5] === 0)) {
      if (g[5] === 0 && g[6] === 0 && g[7] === 0) return true;
      return isPrivateV4([(g[6] >> 8) & 255, g[6] & 255, (g[7] >> 8) & 255, g[7] & 255]);
    }
    return false;
  }
  // 非标准写法：十进制 / 八进制 / 十六进制 IP，转成数值后按 IPv4 规则判
  // 点分形式（0177.0.0.1、0x7f.0.0.1、0177.1 等混合进制）
  if (/^\d+(\.\d+){1,3}$/.test(s) || /^0x[0-9a-f]+(\.[0-9a-fx]+){1,3}$/i.test(s)) {
    const parts = s.split('.').map(x => {
      if (/^0x/i.test(x)) return parseInt(x.slice(2), 16);
      if (/^0[0-7]+$/.test(x)) return parseInt(x, 8);
      return parseInt(x, 10);
    });
    // 少于四段按旧式 a.b.c.d 规则补齐（a=高字节）
    while (parts.length < 4) parts.unshift(0);
    if (parts.length !== 4 || parts.some(n => !isFinite(n) || n < 0 || n > 255)) return true;
    return isPrivateV4(parts);
  }
  if (/^(0x[0-9a-f]+|[0-7]+|\d+)$/i.test(s)) {
    let n;
    if (/^0x/i.test(s)) n = parseInt(s.slice(2), 16);
    else if (/^0[0-7]+$/.test(s)) n = parseInt(s, 8);
    else n = parseInt(s, 10);
    if (!isFinite(n) || n < 0) return true;
    const u = n >>> 0;
    return isPrivateV4([(u >>> 24) & 255, (u >>> 16) & 255, (u >>> 8) & 255, u & 255]);
  }
  return false;
}
function isPrivateV4(p) {
  const a = p[0], b = p[1];
  if (a === 127 || a === 0 || a === 10) return true;
  if (a === 169 && b === 254) return true;                 // 链路本地/云元数据
  if (a === 192 && b === 168) return true;
  if (a === 172 && b >= 16 && b <= 31) return true;
  if (a === 100 && b >= 64 && b <= 127) return true;       // CGNAT
  return false;
}
function safeSubUrl(raw) {
  let u;
  try { u = new URL(String(raw || '')); } catch (e) { return { bad: true }; }
  if (u.protocol !== 'http:' && u.protocol !== 'https:') return { bad: true };
  const host = String(u.hostname || '').replace(/^\[|\]$/g, '').toLowerCase();
  if (!host) return { bad: true };
  // 主机名本身先把各种 IP 编码拦掉
  if (isPrivateIP(host)) return { bad: true, reason: 'private' };
  if (/^(localhost|localhost\.localdomain|metadata\.googleapis\.com|metadata\.goog\.com)$/.test(host)) return { bad: true, reason: 'private' };
  return { ok: true, url: u.toString(), host: host };
}
// DNS 解析后逐条校验：防域名指向内网 + DNS rebinding。用 --connect-to 固定已校验 IP。
function resolveSafe(u, cb) {
  // 入参可能是 URL 对象，也可能是 safeSubUrl() 的结果 { ok, url, host }
  let host = '', port = '', proto = 'https:';
  try {
    if (u && typeof u.hostname === 'string') { host = u.hostname; port = u.port; proto = u.protocol; }
    else { const p = new URL(String((u && (u.url || u.host)) || '')); host = p.hostname; port = p.port; proto = p.protocol; }
  } catch (e) { return cb({ bad: true, reason: 'dns' }); }
  host = String(host || '').replace(/^\[|\]$/g, '').toLowerCase();
  if (!host) return cb({ bad: true, reason: 'dns' });
  if (isPrivateIP(host)) return cb({ bad: true, reason: 'private' });
  const dns = require('dns');
  dns.lookup(host, { all: true }, (err, addrs) => {
    if (err || !addrs || !addrs.length) return cb({ bad: true, reason: 'dns' });
    for (const a of addrs) if (isPrivateIP(a.address)) return cb({ bad: true, reason: 'private' });
    const ip = addrs[0].address;
    // 端口必须用 URL 实际端口，否则非标端口（如 :8080）会让 --connect-to 匹配失效
    const pt = port || (proto === 'https:' ? '443' : '80');
    cb({ ok: true, ip: ip, connectTo: host + ':' + pt + ':' + ip + ':' + pt });
  });
}
function subDecode(text) {
  const raw = String(text || '').replace(/^\uFEFF/, '').trim();
  if (!raw) return { text: '', kind: 'empty' };
  if (raw.indexOf('://') >= 0) return { text: raw, kind: 'plain' };
  if (/^(proxies|proxy-groups|mixed-port|socks-port|port):/m.test(raw)) return { text: raw, kind: 'clash' };
  const compact = raw.replace(/\s+/g, '');
  if (/^[A-Za-z0-9+/=_-]{8,}$/.test(compact)) {
    let d = '';
    try { d = Buffer.from(compact.replace(/-/g, '+').replace(/_/g, '/'), 'base64').toString('utf8'); } catch (e) {}
    if (d.indexOf('://') >= 0) return { text: d, kind: 'base64' };
  }
  return { text: raw, kind: 'unknown' };
}
function safeDecode(s) { try { return decodeURIComponent(String(s || '')); } catch (e) { return String(s || ''); } }
function b64d(s) { try { return Buffer.from(String(s).replace(/-/g, '+').replace(/_/g, '/'), 'base64').toString('utf8'); } catch (e) { return ''; } }
function hostPort(authority) {
  const m = /^\[?([^\]]+?)\]?:(\d{1,5})$/.exec(String(authority || '').trim());
  if (!m) return null;
  const p = parseInt(m[2], 10);
  if (!(p > 0 && p <= 65535)) return null;
  return { host: m[1], port: p };
}
function baseNode(type, host, port, label) {
  const lb = String(label || '').replace(/[\r\n\t]/g, ' ').trim().slice(0, 40);
  return { name: '', type: type, server: host, port: port, pw: '', sni: host,
    label: lb || (type + ' ' + host + ':' + port), insecure: false, entry: 'direct', defaultOn: false };
}
function parseSs(s) {
  let body = s.slice(5);
  let label = '';
  const hi = body.indexOf('#');
  if (hi >= 0) { label = safeDecode(body.slice(hi + 1)); body = body.slice(0, hi); }
  const qi = body.indexOf('?');
  if (qi >= 0) body = body.slice(0, qi);
  let userinfo = '', authority = '';
  const at = body.lastIndexOf('@');
  if (at >= 0) { userinfo = body.slice(0, at); authority = body.slice(at + 1); }
  else {
    const dec = b64d(body);
    const a2 = dec.lastIndexOf('@');
    if (a2 < 0) return { bad: true };
    userinfo = dec.slice(0, a2); authority = dec.slice(a2 + 1);
  }
  const hp = hostPort(authority);
  if (!hp) return { bad: true };
  if (userinfo.indexOf(':') < 0) userinfo = b64d(userinfo);
  const ci = userinfo.indexOf(':');
  if (ci < 0) return { bad: true };
  const n = baseNode('ss', hp.host, hp.port, label);
  n.cipher = safeDecode(userinfo.slice(0, ci)).toLowerCase();
  n.pw = safeDecode(userinfo.slice(ci + 1));
  if (!n.cipher || !n.pw) return { bad: true };
  return n;
}
function parseVmess(s) {
  let body = s.slice(8);
  let label = '';
  const hi = body.indexOf('#');
  if (hi >= 0) { label = safeDecode(body.slice(hi + 1)); body = body.slice(0, hi); }
  let j = null;
  try { j = JSON.parse(b64d(body)); } catch (e) { j = null; }
  if (!j || !j.add) return { unsupported: 'vmess-old' };
  const hp = hostPort(String(j.add).replace(/^\[|\]$/g, '') + ':' + (j.port || 443));
  if (!hp) return { bad: true };
  const n = baseNode('vmess', hp.host, hp.port, label || String(j.ps || ''));
  n.uuid = String(j.id || '').trim();
  if (!n.uuid) return { bad: true };
  n.alterId = parseInt(j.aid, 10) || 0;
  n.sni = String(j.sni || j.host || hp.host);
  n.insecure = j.skip_cert_verify === true || String(j.allowInsecure) === '1';
  n.tls = String(j.tls || '') === 'tls';
  n.net = String(j.net || 'tcp').toLowerCase();
  n.path = String(j.path || '');
  n.host = String(j.host || '');
  return n;
}
function parseSubLine(line) {
  const s = String(line || '').trim();
  const m = /^([a-zA-Z0-9]+):\/\//.exec(s);
  if (!m) return null;
  const scheme = m[1].toLowerCase();
  if (scheme === 'ss') return parseSs(s);
  if (scheme === 'vmess') return parseVmess(s);
  const types = { anytls: 'anytls', hysteria2: 'hysteria2', hy2: 'hysteria2', vless: 'vless', trojan: 'trojan' };
  if (!types[scheme]) return { unsupported: scheme };
  let u;
  try { u = new URL(s); } catch (e) { return { bad: true }; }
  const host = String(u.hostname || '').replace(/^\[|\]$/g, '');
  if (!host) return { bad: true };
  const p = u.port ? parseInt(u.port, 10) : 443;
  const port = (p > 0 && p <= 65535) ? p : 443;
  let user = '';
  try { user = decodeURIComponent(u.username || ''); if (u.password) user += ':' + decodeURIComponent(u.password); }
  catch (e) { user = String(u.username || '') + (u.password ? ':' + u.password : ''); }
  const label = safeDecode(String(u.hash || '').replace(/^#/, ''));
  const type = types[scheme];
  const gp = k => { const v = u.searchParams.get(k); return v === null ? '' : String(v); };
  const flag = t => t === '1' || String(t).toLowerCase() === 'true';
  const n = baseNode(type, host, port, label);
  n.sni = gp('sni') || gp('peer') || gp('servername') || host;
  n.insecure = flag(gp('insecure')) || flag(gp('allowinsecure')) || flag(gp('skip-cert-verify'));
  if (type === 'anytls') n.pw = user;
  if (type === 'vless') {
    n.uuid = user; n.tls = gp('security') === 'tls' || gp('security') === 'reality' || flag(gp('tls'));
    n.flow = gp('flow'); n.fp = gp('fp'); n.net = (gp('type') || 'tcp').toLowerCase();
    n.path = gp('path'); n.host = gp('host'); n.pbk = gp('pbk'); n.sid = gp('sid');
    if (gp('security') === 'reality') n.reality = true;
  }
  if (type === 'trojan') {
    n.pw = user; n.tls = true; n.net = (gp('type') || 'tcp').toLowerCase();
    n.path = gp('path'); n.host = gp('host'); n.fp = gp('fp');
  }
  if (type === 'hysteria2') {
    n.pw = user;
    if (gp('obfs').toLowerCase() === 'salamander' && gp('obfs-password')) { n.obfs = 'salamander'; n.obfsPw = gp('obfs-password'); }
    const mp = (gp('mport') || gp('ports')).replace(/:/g, '-');
    if (/^\d{1,5}-\d{1,5}$/.test(mp)) n.ports = mp;
    const up = parseFloat(gp('up')), down = parseFloat(gp('down'));
    if (up > 0 && up < 10000) n.up = Math.round(up);
    if (down > 0 && down < 10000) n.down = Math.round(down);
  }
  return n;
}
function setClash(f, key, val) {
  let v = String(val == null ? '' : val).trim();
  // 去掉行尾注释：值后面跟空白再跟 # 的情况（server: hk.x.com  # 备注）
  v = v.replace(/\s+#.*$/, '').trim();
  if (/^".*"$/.test(v) || /^'.*'$/.test(v)) v = v.slice(1, -1);
  f[key] = v.trim();
}
function parseClashYaml(raw) {
  const lines = String(raw || '').split(/\r?\n/);
  const nodes = [], unsupported = {};
  let inP = false, cur = null, stack = [];
  const flush = () => {
    if (!cur) return;
    const f = cur.fields || {};
    const t0 = String(f.type || '').toLowerCase();
    const t = t0 === 'hy2' ? 'hysteria2' : t0;
    cur = null; stack = [];
    if (['ss', 'vmess', 'vless', 'trojan', 'hysteria2', 'anytls'].indexOf(t) < 0) {
      unsupported[t0 || 'unknown'] = (unsupported[t0 || 'unknown'] || 0) + 1;
      return;
    }
    const hp = hostPort(String(f.server || '').replace(/^\[|\]$/g, '') + ':' + (f.port || 443));
    if (!hp) return;
    const n = baseNode(t, hp.host, hp.port, f.name);
    n.pw = String(f.password || '');
    n.uuid = String(f.uuid || '');
    n.cipher = String(f.cipher || 'aes-128-gcm').toLowerCase();
    n.alterId = parseInt(f.alterId, 10) || 0;
    n.sni = String(f.servername || f.sni || hp.host);
    n.insecure = String(f['skip-cert-verify'] || '').toLowerCase() === 'true';
    n.net = String(f.network || 'tcp').toLowerCase();
    n.path = String(f['ws-opts.path'] || f['grpc-opts.grpc-service-name'] || f.path || '');
    n.host = String(f['ws-opts.headers.Host'] || f['ws-opts.headers.host'] || '');
    n.fp = String(f['client-fingerprint'] || '');
    if (t === 'vmess') n.tls = String(f.tls || '').toLowerCase() === 'true';
    if (t === 'trojan') n.tls = String(f.tls || 'true').toLowerCase() !== 'false';
    if (t === 'vless') {
      n.tls = String(f.tls || 'true').toLowerCase() !== 'false';
      n.flow = String(f.flow || '');
      if (f['reality-opts.public-key']) { n.reality = true; n.pbk = f['reality-opts.public-key']; n.sid = String(f['reality-opts.short-id'] || ''); }
    }
    if (t === 'hysteria2') { n.obfs = String(f.obfs || ''); n.obfsPw = String(f['obfs-password'] || ''); }
    nodes.push(n);
  };
  for (let i = 0; i < lines.length; i++) {
    const l = lines[i];
    if (!inP) { if (/^\s*proxies:\s*$/.test(l)) inP = true; continue; }
    if (/^\S/.test(l)) break;
    if (!l.trim()) continue;
    const indent = l.match(/^ */)[0].length;
    const t = l.trim();
    const im = /^-\s+(.*)$/.exec(t);
    if (im) {
      flush();
      cur = { fields: {} };
      const kv = /^([A-Za-z0-9_-]+):\s*(.*)$/.exec(im[1]);
      if (kv) setClash(cur.fields, kv[1], kv[2]);
      continue;
    }
    if (!cur) continue;
    const kv = /^([A-Za-z0-9_-]+):\s*(.*)$/.exec(t);
    if (!kv) continue;
    while (stack.length && stack[stack.length - 1].indent >= indent) stack.pop();
    if (kv[2] === '') { stack.push({ key: kv[1], indent: indent }); continue; }
    const prefix = stack.map(x => x.key).join('.');
    setClash(cur.fields, prefix ? prefix + '.' + kv[1] : kv[1], kv[2]);
  }
  flush();
  return { nodes: nodes, unsupported: unsupported };
}
function parseSubText(text) {
  const dec = subDecode(text);
  const seen = {}, nodes = [], unsupported = {}, byType = {};
  const push = n => {
    if (!n) return;
    if (n.unsupported) { unsupported[n.unsupported] = (unsupported[n.unsupported] || 0) + 1; return; }
    if (n.bad) return;
    if (infoLabel(n.label)) return;
    const key = nodeKey(n);
    if (seen[key]) return;
    seen[key] = 1;
    n.name = 'S-' + crypto.createHash('sha1').update([n.type, n.server, n.port, n.pw, n.uuid || '', n.label].join('|')).digest('hex').slice(0, 8);
    nodes.push(n);
  };
  if (dec.kind === 'clash') {
    const r = parseClashYaml(dec.text);
    (r.nodes || []).forEach(push);
    Object.keys(r.unsupported || {}).forEach(k => { unsupported[k] = (unsupported[k] || 0) + r.unsupported[k]; });
  } else {
    dec.text.split(/[\r\n]+/).map(t => t.trim()).filter(Boolean).forEach(ln => {
      if (!/^[a-zA-Z0-9]+:\/\//.test(ln)) return;
      push(parseSubLine(ln));
    });
  }
  const used = {};
  nodes.forEach(n => {
    if (!used[n.name]) { used[n.name] = 1; return; }
    used[n.name]++;
    n.name = n.name + '-' + used[n.name];
  });
  const hostCount = {};
  nodes.forEach(n => { hostCount[n.server] = (hostCount[n.server] || 0) + 1; });
  nodes.forEach(n => { n.entry = hostCount[n.server] > 1 ? 'shared' : 'direct'; byType[n.type] = (byType[n.type] || 0) + 1; });
  return { nodes: nodes, byType: byType, unsupported: unsupported, kind: dec.kind };
}
function parseUserInfo(h) {
  const m = /subscription-userinfo:\s*([^\r\n]+)/i.exec(String(h || ''));
  if (!m) return null;
  const o = {};
  m[1].split(';').forEach(p => { const kv = p.split('='); if (kv.length === 2) o[kv[0].trim().toLowerCase()] = Number(kv[1]) || 0; });
  return { upload: o.upload || 0, download: o.download || 0, total: o.total || 0, expire: o.expire || 0 };
}
const CLASHUA = 'clash-verge/v1.7.7';
// 机场（v2board 等）只在 Clash 系 UA 下返回 subscription-userinfo 头，v2rayN UA 只给节点正文。
// 所以正文照旧用 v2rayN UA 拿，流量/到期再单独用 Clash UA 拉一次响应头（不要正文）。
function probeUserInfo(url, viaProxy, cb) {
  curlSub(url, viaProxy, r => { cb(parseUserInfo(r.headers)); }, CLASHUA);
}
function curlSub(url, viaProxy, cb, ua) {
  const chk = safeSubUrl(url);
  if (chk.bad) { cb({ err: new Error('bad url'), stderr: '订阅地址不合法或指向内网' }); return; }
  const tag = process.pid + '.' + Date.now() + '.' + Math.floor(Math.random() * 1e6);
  const hdr = path.join(PANEL, 'sub.hdr.' + tag + '.tmp'), bod = path.join(PANEL, 'sub.body.' + tag + '.tmp');
  // 提前返回时也要清掉 curl 留下的临时文件，否则会越积越多
  const cleanup = () => { try { fs.unlinkSync(bod); } catch (e) {} try { fs.unlinkSync(hdr); } catch (e) {} };
  // 先 DNS 解析并确认是公网 IP；重定向手动逐跳校验，防止 redirect 打到内网
  resolveSafe(chk, resolved => {
    if (resolved.bad) { cb({ err: new Error('unsafe host'), stderr: resolved.reason === 'private' ? '订阅地址指向内网' : '域名解析失败' }); return; }
    const targets = [{ url: chk.url, connectTo: resolved.connectTo }];
    let hop = 0, lastHeaders = '';
    const step = () => {
      const cur = targets[targets.length - 1];
      const args = ['-sS', '--noproxy', noproxyFor(viaProxy), '--max-time', '30', '--max-redirs', '0',
        '--proto', '=https,http', '--proto-redir', '=https,http', '--max-filesize', '5242880',
        '-A', ua || SUBUA, '-H', 'Accept: */*', '-D', hdr, '-o', bod];
      // 直连时用 --connect-to 固定已校验 IP，防 DNS rebinding；走代理时由代理解析
      if (viaProxy) args.push('-x', 'http://127.0.0.1:' + MIXED_PORT);
      else args.push('--connect-to', cur.connectTo);
      args.push(cur.url);
      execFile(CURL_EXE, args, { timeout: 40000 }, (err, so, se) => {
        let headText = '';
        try { headText = fs.readFileSync(hdr, 'utf8'); } catch (e) {}
        if (headText) lastHeaders = headText;
        // 解析 3xx Location，逐跳校验目标
        let loc = '';
        const lm = /^location:\s*(\S+)/im.exec(headText.replace(/\r/g, ''));
        if (lm && !err && hop < 5) {
          try { loc = new URL(lm[1], cur.url).toString(); } catch (e) { loc = ''; }
        }
        if (loc) {
          const next = safeSubUrl(loc);
          if (next.bad) { cleanup(); cb({ err: new Error('unsafe redirect'), stderr: '订阅跳转到了内网地址' }); return; }
          hop++;
          resolveSafe(next, rr => {
            if (rr.bad) { cleanup(); cb({ err: new Error('unsafe redirect'), stderr: '订阅跳转目标不安全' }); return; }
            targets.push({ url: next.url, connectTo: rr.connectTo });
            step();
          });
          return;
        }
        let bodyText = '';
        try { bodyText = fs.readFileSync(bod, 'utf8'); } catch (e) {}
        try { fs.unlinkSync(bod); } catch (e) {}
        try { fs.unlinkSync(hdr); } catch (e) {}
        cb({ err: err, stderr: String(se || ''), body: bodyText, headers: lastHeaders });
      });
    };
    step();
  });
}
function fetchSubNodes(url, cb) {
  const attempt = (viaProxy, done) => curlSub(url, viaProxy, r => {
    if (r.err) return done({ err: '下载失败：' + String(r.stderr || r.err.message).slice(0, 120) });
    const parsed = parseSubText(r.body);
    if (!parsed.nodes || !parsed.nodes.length) return done({ err: '下载到了内容但没有可识别的节点（' + r.body.length + ' 字节）', kind: parsed.kind });
    const info = parseUserInfo(r.headers);
    if (info) return done({ nodes: parsed.nodes, byType: parsed.byType, unsupported: parsed.unsupported, info: info, kind: parsed.kind });
    // 补拉流量/到期信息必须沿用刚才成功的通道：订阅只有走代理才拿得到时，
    // 这里写死直连会让流量和到期永远显示「未知」。
    probeUserInfo(url, viaProxy, info2 => {
      done({ nodes: parsed.nodes, byType: parsed.byType, unsupported: parsed.unsupported, info: info2, kind: parsed.kind });
    });
  });
  attempt(false, r1 => {
    if (r1 && r1.nodes) return cb(r1);
    attempt(true, r2 => {
      if (r2 && r2.nodes) return cb(r2);
      cb(r1 || r2 || { err: '下载失败' });
    });
  });
}
function setNodes(list) {
  const uniq = {}, keep = [];
  (list || []).forEach(n => { if (!n || !n.name) return; if (uniq[n.name]) return; uniq[n.name] = 1; keep.push(n); });
  NODES = keep;
  Object.keys(INDEPENDENT).forEach(k => { delete INDEPENDENT[k]; });
  NODES.forEach(n => { if (n.type === 'hysteria2' || n.entry === 'direct') INDEPENDENT[n.name] = true; });
}
function infoLabel(label) {
  const s = String(label || '');
  return /流量|到期|剩余|官网|订阅|购买|客服|重置|邀请|续费|访问地址|电报|频道/.test(s) || /^\d{4}-\d{2}-\d{2}$/.test(s) ||
    /^\d+(\.\d+)?\s*(GB|TB|MB)$/i.test(s) || /^https?:\/\//i.test(s) || /^网址[：:]/.test(s);
}
function nodeKey(n) { return [n.type, n.server, n.port, n.pw, n.uuid || '', n.net || '', n.sni || '', n.label || ''].join('|'); }
// 不看备注名的身份：机场改备注后测速/延迟结果仍能对上
function idKey(n) { return [n.type, n.server, n.port, n.pw, n.uuid || '', n.net || '', n.sni || ''].join('|'); }
function subsPub() {
  const s = readSub();
  return s.items.map(x => ({ id: x.id, name: x.name, url: maskSub(x.url), intervalH: x.intervalH, updated: x.updated, lastErr: x.lastErr || '' }));
}
/* 拉取全部启用订阅（逐条顺序拉，单条失败不影响其它），合并节点、保住池子与测速结果，只应用一次配置 */
function refreshSubs(opts, cb) {
  opts = opts || {};
  const sub = readSub();
  // 可选：先拿一份待启用的订阅列表试下载，成功才落盘，避免坏链接把旧订阅覆盖掉
  const pre = Array.isArray(opts.items) ? opts.items : null;
  const url = String(opts.url || '').trim();
  if (url) {
    let it = sub.items.filter(x => x.url === url)[0];
    if (!it) {
      it = { id: 's' + Date.now().toString(36), url: url, name: String(opts.name || ('订阅 ' + (sub.items.length + 1))),
        intervalH: Math.max(1, Math.min(720, Number(opts.intervalH) || 24)), updated: 0, lastTry: 0, lastErr: '', enabled: true };
      sub.items.push(it);
    } else if (opts.intervalH) { it.intervalH = Math.max(1, Math.min(720, Number(opts.intervalH) || it.intervalH)); }
  }
  const items = (pre || sub.items).filter(x => x.enabled !== false);
  if (!items.length) return cb({ error: '先添加一条订阅地址' });
  const out = [];
  let i = 0;
  const finish = () => {
    const good = out.filter(x => x.r && x.r.nodes && x.r.nodes.length);
    if (!good.length) { if (!pre) saveSub(sub); return cb({ error: '所有订阅都下载失败：' + ((items[0] && items[0].lastErr) || '下载失败') }); }
    const merged = [], seen = {}, byType = {}, uns = {};
    good.forEach(x => {
      const bt = x.r.byType || {};
      Object.keys(bt).forEach(t => { byType[t] = (byType[t] || 0) + bt[t]; });
      const uu = x.r.unsupported || {};
      Object.keys(uu).forEach(t => { uns[t] = (uns[t] || 0) + uu[t]; });
      (x.r.nodes || []).forEach(n => { const k = nodeKey(n); if (seen[k]) return; seen[k] = 1; merged.push(n); });
    });
    // old 是回滚用的快照，必须保持订阅刷新前的原样，不能被下面的标记污染。
    // manual 是从 old 里筛出来的对象引用，直接 n.manual = true 改的就是 old 自己，
    // 于是回滚 setNodes(old) 会把「手动节点」标记一起写回 nodes.json，
    // 下次刷新这些订阅节点就被永久当成手动节点留着，再也清不掉。
    // 所以筛出来之后克隆一份再改，defaultOn 也只打在克隆上（nodes = merged + 这些克隆）。
    const old = JSON.parse(JSON.stringify(NODES));
    const oldByName = {};
    old.forEach(n => { oldByName[n.name] = n; });
    const byId = {};
    merged.forEach(n => { byId[idKey(n)] = n.name; });
    const incomingNames = {};
    merged.forEach(n => { incomingNames[n.name] = 1; });
    const subNames = sub.names || [];
    const manual = old.filter(n => {
      if (incomingNames[n.name]) return false;
      if (n.manual) return true;
      if (byId[idKey(n)]) return false;
      if (subNames.indexOf(n.name) >= 0) return false;
      return true;
    }).map(n => JSON.parse(JSON.stringify(n)));
    manual.forEach(n => { n.manual = true; });
    const manualClean = manual.filter(n => !infoLabel(n.label));
    const nodes = merged.concat(manualClean);
    const oldSel = readState().selected;
    const mapped = [];
    oldSel.forEach(nm => {
      if (nodes.some(n => n.name === nm)) { mapped.push(nm); return; }
      const o = oldByName[nm];
      if (o && byId[idKey(o)]) { mapped.push(byId[idKey(o)]); return; }
      const sameLabel = nodes.filter(n => n.label && n.label === (o && o.label))[0];
      if (sameLabel) { mapped.push(sameLabel.name); }
    });
    let sel = mapped.filter((nm, i2) => mapped.indexOf(nm) === i2);
    if (!sel.length) {
      const indepN = nodes.filter(n => INDEPENDENT[n.name] || n.entry === 'direct');
      sel = (indepN.length ? indepN : nodes).slice(0, 6).map(n => n.name);
    }
    setNodes(nodes);
    nodes.forEach(n => { n.defaultOn = sel.indexOf(n.name) >= 0; });
    // 测速结果的裁剪放到应用成功之后：先裁再应用的话，写配置失败时
    // 旧节点的延迟/速度数据已经被删掉，回滚也救不回来。
    const resBefore = readRes();
    const keep = {};
    Object.keys(resBefore).forEach(k => {
      if (nodes.some(n => n.name === k)) { keep[k] = resBefore[k]; return; }
      const o = oldByName[k];
      if (o && byId[idKey(o)]) { keep[byId[idKey(o)]] = resBefore[k]; }
    });
    applyConfig(sel, ar => {
      if (!ar || !ar.ok) {
        setNodes(old);
        try { writeAtomic(NODES_FILE, JSON.stringify(old, null, 2)); } catch (e) {}
        try { saveRes(resBefore); } catch (e) {}
        log('sub apply failed: ' + (ar && ar.error));
        return cb({ error: '节点已下载，但写配置失败，已回退：' + ((ar && ar.error) || '') });
      }
      try { saveRes(keep); } catch (e) { log('saveRes keep failed: ' + e.message); }
      try { writeAtomic(NODES_FILE, JSON.stringify(nodes, null, 2)); } catch (e) { log('nodes.json write failed: ' + e.message); }
      saveState(sel, null, null);
      const okIds = {};
      good.forEach(x => { okIds[x.it.id] = 1; });
      sub.items.forEach(x => { if (okIds[x.id]) x.updated = Date.now(); });
      sub.names = merged.map(n => n.name);
      sub.manual = manual.map(n => n.name);
      sub.updated = Date.now();
      sub.info = (good[0].r.info || null);
      if (pre) sub.items = pre;
      saveSub(sub);
      log('subs refreshed ' + nodes.length + ' nodes, items=' + items.length + ' sel=' + sel.length);
      // 桌面端会从返回值里读 mainNow 来显示「主出口：xxx」，以前这里根本没返回，界面上永远是空的。
      api('GET', '/proxies/' + encodeURIComponent(G_MAIN), null, (e, c, b) => {
        let now = '';
        try { now = JSON.parse(b || '{}').now || ''; } catch (x) {}
        cb({ ok: true, total: nodes.length, byType: byType, unsupported: uns, selected: sel.length, members: ar.members,
          mainNow: now, info: good[0].r.info || null, kind: good[0].r.kind, items: items.length,
          failed: out.filter(x => !(x.r && x.r.nodes)).map(x => x.it.name + '：' + x.it.lastErr) });
      });
    });
  };
  const next = () => {
    if (i >= items.length) return finish();
    const it = items[i++];
    let done = false;
    const onR = r2 => {
      if (done) return;
      done = true;
      it.lastTry = Date.now();
      if (r2 && r2.nodes) { it.lastErr = ''; } else { it.lastErr = safeErr((r2 && (r2.err || r2.error)) || '下载失败'); }
      out.push({ it: it, r: r2 });
      next();
    };
    // 单个订阅出错只影响这一条，不能把整个面板带崩
    try { fetchSubNodes(it.url, onR); } catch (e) { onR({ err: '下载异常：' + safeErr(e) }); }
  };
  next();
}
function importSub(url, cb) { refreshSubs({ url: url }, cb); }

function proxyBlock(n) {
  if (n.type === 'hysteria2') {
    const up = n.up > 0 ? n.up : 100, down = n.down > 0 ? n.down : 100;
    const L = ['  - name: ' + q(n.name), '    type: hysteria2', '    server: ' + hostQ(n.server), '    port: ' + portQ(n.port),
      '    password: ' + q(n.pw), '    sni: ' + q(n.sni), '    skip-cert-verify: ' + (n.insecure ? 'true' : 'false'),
      '    up: "' + up + ' Mbps"', '    down: "' + down + ' Mbps"'];
    if (n.obfs === 'salamander' && n.obfsPw) { L.push('    obfs: salamander'); L.push('    obfs-password: ' + q(n.obfsPw)); }
    if (n.ports) L.push('    server_ports: [' + q(String(n.ports).replace('-', ':')) + ']');
    return L.join('\n');
  }
  if (n.type === 'ss') {
    return ['  - name: ' + q(n.name), '    type: ss', '    server: ' + hostQ(n.server), '    port: ' + portQ(n.port),
      '    cipher: ' + q(n.cipher || 'aes-128-gcm'), '    password: ' + q(n.pw), '    udp: true'].join('\n');
  }
  if (n.type === 'vmess') {
    const L = ['  - name: ' + q(n.name), '    type: vmess', '    server: ' + hostQ(n.server), '    port: ' + portQ(n.port),
      '    uuid: ' + q(n.uuid), '    alterId: ' + (n.alterId || 0), '    cipher: auto', '    udp: true',
      '    tls: ' + (n.tls ? 'true' : 'false'), '    servername: ' + q(n.sni),
      '    skip-cert-verify: ' + (n.insecure ? 'true' : 'false'), '    client-fingerprint: chrome'];
    return L.concat(netLines(n)).join('\n');
  }
  if (n.type === 'vless') {
    const L = ['  - name: ' + q(n.name), '    type: vless', '    server: ' + hostQ(n.server), '    port: ' + portQ(n.port),
      '    uuid: ' + q(n.uuid), '    udp: true', '    tls: ' + (n.tls ? 'true' : 'false'),
      '    servername: ' + q(n.sni), '    skip-cert-verify: ' + (n.insecure ? 'true' : 'false'),
      '    client-fingerprint: ' + q(n.fp || 'chrome')];
    if (n.flow) L.push('    flow: ' + q(n.flow));
    if (n.reality) {
      L.push('    reality-opts:');
      L.push('      public-key: ' + q(n.pbk || ''));
      if (n.sid) L.push('      short-id: ' + q(n.sid));
    }
    return L.concat(netLines(n)).join('\n');
  }
  if (n.type === 'trojan') {
    const L = ['  - name: ' + q(n.name), '    type: trojan', '    server: ' + hostQ(n.server), '    port: ' + portQ(n.port),
      '    password: ' + q(n.pw), '    sni: ' + q(n.sni), '    skip-cert-verify: ' + (n.insecure ? 'true' : 'false'),
      '    udp: true', '    client-fingerprint: ' + q(n.fp || 'chrome')];
    return L.concat(netLines(n)).join('\n');
  }
  return ['  - name: ' + q(n.name), '    type: anytls', '    server: ' + hostQ(n.server), '    port: ' + portQ(n.port),
    '    password: ' + q(n.pw), '    sni: ' + q(n.sni), '    skip-cert-verify: ' + (n.insecure === false ? 'false' : 'true'),
    '    client-fingerprint: chrome', '    udp: true'].join('\n');
}
function netLines(n) {
  const L = [];
  if (n.net === 'ws') {
    L.push('    network: ws');
    L.push('    ws-opts:');
    L.push('      path: ' + q(n.path || '/'));
    if (n.host) { L.push('      headers:'); L.push('        Host: ' + q(n.host)); }
  } else if (n.net === 'grpc') {
    L.push('    network: grpc');
    L.push('    grpc-opts:');
    L.push('      grpc-service-name: ' + q(n.path || ''));
  }
  return L;
}

function group(name, type, members, extra) {
  const lines = ['  - name: ' + q(name), '    type: ' + type];
  (extra || []).forEach(l => lines.push('    ' + l));
  lines.push('    proxies: [' + members.map(q).join(', ') + ']');
  return lines.join('\n');
}

function buildConfig(selected, modeOverride) {
  // 单个坏节点（server 带空格/#、port 非法）不能让整份配置生成失败
  const usable = [], ptexts = [];
  NODES.forEach(n => {
    try { ptexts.push(proxyBlock(n)); usable.push(n); }
    catch (e) { log('skip bad node ' + n.name + ': ' + e.message); }
  });
  const names = usable.map(n => n.name);
  const isUsable = nm => names.indexOf(nm) >= 0;
  const sel = selected.filter(isUsable);
  if (!sel.length) return null;
  const st0 = readState();
  const tunLines = st0.tun ? [
    'tun:',
    '  enable: true',
    '  stack: gvisor',
    '  auto-route: true',
    '  auto-detect-interface: true',
    '  device: Mihomo',
    '  dns-hijack:',
    '    - any:53',
    'dns:',
    '  enable: true',
    '  ipv6: false',
    '  enhanced-mode: fake-ip',
    '  fake-ip-range: 198.18.0.1/16',
    '  fake-ip-filter:',
    '    - "*.lan"',
    '    - "+.local"',
    '  nameserver:',
    '    - 223.5.5.5',
    '    - 119.29.29.29',
    '  fallback:',
    '    - tls://1.1.1.1:853',
    '    - tls://8.8.8.8:853',
  ] : [];
  const useMode = (modeOverride === 'global' || modeOverride === 'direct' || modeOverride === 'rule') ? modeOverride : (st0.mode || 'rule');
  const indep = names.filter(n => INDEPENDENT[n]);
  const liveSel = sel.filter(n => INDEPENDENT[n]);
  // 流媒体组绝不能为空（空组 = 配置校验失败 = 每次应用都报「配置校验不通过」）。
  // 只勾选了共享入口的节点时 liveSel/indep 都是空的，这时退回 sel。
  const liveSrc = liveSel.length ? liveSel : (indep.length ? indep : sel);
  const liveList = ordered(liveSrc.slice(0, 4), st0.head[G_STREAM]);
  const mainList = ordered(sel, st0.head[G_MAIN]);
  // 登录组优先用测过延迟、且延迟最低的独立入口；没有测速数据就退回独立入口/已选节点。
  // （原来写死了一串作者自己机场的节点名，订阅节点叫 S-<sha1>，永远匹配不上。）
  const res0 = readRes();
  let loginList = indep.filter(n => res0[n] && res0[n].delay > 0)
    .sort((a, b) => res0[a].delay - res0[b].delay).slice(0, 4);
  if (loginList.length < 2) loginList = (indep.length ? indep : sel).slice(0, 4);
  if (!loginList.length) loginList = sel.slice(0, 1);
  const hc = ['url: "' + TEST_URL + '"', 'interval: 60', 'timeout: 3000', 'lazy: false'];
  const customRules = readRules().map(ruleLine);
  const groups = [
    group(G_STREAM, 'fallback', liveList, ['url: "' + TEST_URL + '"', 'interval: 300', 'timeout: 5000', 'lazy: false']),
    group(G_MAIN, 'fallback', mainList, hc),
    group(G_POOL, 'load-balance', sel, ['strategy: consistent-hashing', 'url: "' + TEST_URL + '"', 'interval: 120', 'timeout: 3000', 'lazy: true']),
    group(G_LOGINPOOL, 'fallback', loginList, ['url: "' + TEST_URL + '"', 'interval: 120', 'timeout: 4000', 'lazy: false']),
    group(G_LOGIN, 'select', [G_LOGINPOOL].concat(loginList)),
    group(G_TEST, 'select', names),
    group(G_OUT, 'select', [G_MAIN, G_POOL, G_STREAM, G_LOGIN].concat(sel, names.filter(n => sel.indexOf(n) < 0))),
  ].join('\n');
  const rules = [
    '  - IP-CIDR,127.0.0.0/8,DIRECT,no-resolve',
    '  - IP-CIDR,192.168.0.0/16,DIRECT,no-resolve',
    '  - IP-CIDR,10.0.0.0/8,DIRECT,no-resolve',
    ...customRules,
    '  - DOMAIN-SUFFIX,youtube.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,googlevideo.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,ytimg.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,ggpht.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,youtubei.googleapis.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,youtu.be,' + G_STREAM,
    '  - DOMAIN-SUFFIX,stripchat.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,stripcash.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,doppiocdn.media,' + G_STREAM,
    '  - DOMAIN-SUFFIX,doppiocdn.org,' + G_STREAM,
    '  - DOMAIN-SUFFIX,doppiocdn.net,' + G_STREAM,
    '  - DOMAIN-SUFFIX,highwebmedia.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,mmcdn.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,doppiocdn.com,' + G_STREAM,
    '  - DOMAIN-SUFFIX,google.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,googleapis.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,gstatic.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,github.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,githubusercontent.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,openai.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,chatgpt.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,anthropic.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,claude.ai,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,oaistatic.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,oaiusercontent.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,claudeusercontent.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,accounts.google.com,' + G_LOGIN,
    '  - DOMAIN-SUFFIX,cn,DIRECT',
    '  - GEOIP,CN,DIRECT,no-resolve',
    '  - MATCH,' + G_OUT,
  ].join('\n');
  return [
    'mixed-port: ' + MIXED_PORT,
    'allow-lan: ' + (st0.allowLan ? 'true' : 'false'),
    ...(st0.allowLan ? [] : ['bind-address: 127.0.0.1']),
    // 局域网共享必须带认证，否则同网段任何人可借用出口并探测内网。
    // skip-auth-prefixes 放行本机 loopback：本机系统代理、浏览器和内部自检不带凭据也能用，
    // 只有从局域网访问的来客才需要用户名密码。
    ...(st0.allowLan ? ['authentication:', '  - "falcon:' + SECRET + '"',
      'skip-auth-prefixes:', '  - "127.0.0.1/8"', '  - "::1/128"'] : []),
    'mode: ' + useMode,
    'log-level: warning',
    'log-file: ' + DIR + '/logs/mihomo.log',
    'ipv6: true',
    'external-controller: 127.0.0.1:' + CTL_PORT,
    'secret: "' + SECRET + '"',
    'unified-delay: true',
    'tcp-concurrent: true',
    // 域名嗅探：从 HTTP Host / TLS SNI 还原域名，修正 fake-ip 下规则按 IP 匹配导致的分流不准。
    // 不写 override-destination，沿用内核默认 true；skip-domain 排除 SNI 不是域名的设备，
    // 否则会把它们嗅探成奇怪的域名，反而把规则带偏。
    'sniffer:',
    '  enable: true',
    '  sniff:',
    '    HTTP:',
    '      ports: [80, 8080-8880]',
    '    TLS:',
    '      ports: [443, 8443]',
    '  skip-domain:',
    '    - "Mijia Cloud"',
    '    - "+.push.apple.com"',
    ...tunLines,
    'profile:',
    '  store-selected: false',
    '  store-fake-ip: true',
    'listeners:',
    '  - name: speedtest',
    '    type: mixed',
    '    port: ' + SPEED_PORT,
    '    listen: 127.0.0.1',
    '    proxy: ' + G_TEST,
    'proxies:',
    ptexts.join('\n'),
    'proxy-groups:',
    groups,
    'rules:',
    rules,
    '',
  ].join('\n');
}

function api(method, p, body, cb, timeoutMs) {
  const data = body ? JSON.stringify(body) : '';
  let done = false;
  const fin = (e, code, buf) => { if (done) return; done = true; cb(e, code, buf); };
  const to = Math.max(1000, Math.min(60000, timeoutMs || 8000));
  const req = http.request({ host: HOST, port: CTL_PORT, path: p, method: method, timeout: to,
    headers: { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(data), 'Authorization': 'Bearer ' + SECRET } },
    res => {
      let buf = '';
      res.on('data', d => buf += d);
      res.on('end', () => fin(null, res.statusCode, buf));
      // 内核重启会 RST 连接：body 传到一半时既没有 end 也没有 req error，回调会永久丢失
      res.on('aborted', () => fin(new Error('response aborted')));
      res.on('error', e => fin(e));
      res.on('close', () => { if (!res.complete) fin(new Error('response closed early')); });
    });
  req.on('error', e => fin(e));
  req.on('timeout', () => { req.destroy(); fin(new Error('timeout')); });
  if (data) req.write(data);
  req.end();
}

function checkConfig(file, cb) {
  execFile(EXE, ['-t', '-d', DIR, '-f', file], { timeout: 20000 }, (err, so, se) => { if (err) log('config test failed: ' + String(se || so).slice(0, 500)); cb(!!err); });
}

const applyQueue = [];
let applying = false;
function applyConfig(sel, cb, modeOpt) {
  applyQueue.push({ sel: sel, cb: cb, mode: modeOpt });
  if (!applying) { nextApply(); }
}
let applyWait = 0;
function nextApply() {
  let job = null;
  try { job = applyQueue[0]; } catch (e) {}
  if (!job) { applying = false; return; }
  // 正在测速时不能换配置：PUT /configs 会把测速组重置，速度会记到别的节点上
  if (speedBusy && applyWait < 120) {
    applying = true; applyWait++;
    setTimeout(nextApply, 500);
    return;
  }
  applyWait = 0;
  applyQueue.shift();
  applying = true;
  try {
    doApply(job, () => { applying = false; nextApply(); });
  } catch (e) {
    log('apply crashed: ' + (e && e.stack || e));
    try { job.cb({ ok: false, error: 'apply crashed: ' + (e && e.message || e) }); } catch (x) {}
    applying = false;
    setTimeout(nextApply, 50);
  }
}
function doApply(job, done) {
  const sel = job.sel;
  const text = buildConfig(sel, job.mode);
  if (!text) { job.cb({ ok: false, error: 'empty selection' }); return done(); }
  const tmp = CFG + '.new.' + process.pid + '.' + Date.now();
  try { fs.writeFileSync(tmp, text); } catch (e) { job.cb({ ok: false, error: 'write failed: ' + e.message }); return done(); }
  checkConfig(tmp, bad => {
    if (bad) { try { fs.unlinkSync(tmp); } catch (e) {} job.cb({ ok: false, error: 'config test failed, not applied' }); return done(); }
    try {
      if (fs.existsSync(CFG)) {
        try { fs.copyFileSync(CFG, CFG + '.rollback.tmp'); } catch (e1) {}
        if (fs.existsSync(BAK)) fs.copyFileSync(BAK, BAK2);
        fs.copyFileSync(CFG, BAK);
      }
      fs.renameSync(tmp, CFG);
    } catch (e) { job.cb({ ok: false, error: 'replace failed: ' + e.message }); return done(); }
    api('PUT', '/configs', { path: CFG }, (e, code, body) => {
      if (!e && code === 204) {
        api('GET', '/proxies/' + encodeURIComponent(G_STREAM), null, (e2, c2, b2) => {
          let ok = false;
          try { const j = JSON.parse(b2 || '{}'); ok = Array.isArray(j.all) && j.all.length > 0; } catch (x) {}
          if (!ok) return rollbackJob(job, 'reload mismatch', done);
          probe(ok2 => {
            if (!ok2) return rollbackJob(job, 'traffic probe failed after reload', done);
            try { fs.copyFileSync(CFG, CFG + '.lastgood'); } catch (x) { log('lastgood copy failed: ' + x.message); }
            try {
              const st = readState();
              saveState(sel, st.head, job.mode || st.mode);
            } catch (x) { log('saveState after apply failed: ' + x.message); }
            job.cb({ ok: true, status: code, members: sel.length });
            done();
          });
        });
        return;
      }
      rollbackJob(job, 'reload failed: ' + String(body || (e && e.message) || code).slice(0, 200), done);
    });
  });
}
function rollbackJob(job, why, done) {
  log('rollback: ' + why);
  let fin = false;
  const end = () => { if (!fin) { fin = true; job.cb({ ok: false, error: why }); done(); } };
  try {
    const GOOD = CFG + '.lastgood';
    const SNAP = CFG + '.rollback.tmp';
    const src = fs.existsSync(SNAP) ? SNAP : (fs.existsSync(BAK) ? BAK : (fs.existsSync(GOOD) ? GOOD : ''));
    if (src) {
      fs.copyFileSync(src, CFG);
      api('PUT', '/configs', { path: CFG }, (er, c) => {
        if (er || c !== 204) { api('PUT', '/configs', { path: CFG }, () => end()); return; }
        end();
      });
      return;
    }
  } catch (e) { log('rollback failed: ' + e.message); }
  end();
}

// ---- 一键自救：通就不动；不通依次「重启核心 → 逐个换出口」----
function quickProbe(cb) {
  // 走 MATCH -> 主出口，和用户实际流量同一条线；gstatic 走的是登录出口，测不准
  // 多个探测地址依次试，任意一个 200/204 就算通（单点被墙/抽风不再误判成断网）
  const tryAt = i => {
    if (i >= HEAL_URLS.length) return cb(false);
    execFile(CURL_EXE, ['-s', '--noproxy', noproxyFor(true), '-o', 'NUL', '-w', '%{http_code}', '--max-time', '8',
      '-x', 'http://127.0.0.1:' + MIXED_PORT, HEAL_URLS[i]], { timeout: 12000 }, (err, stdout) => {
      const c = String(stdout || '').trim();
      if (!err && (c === '200' || c === '204')) return cb(true);
      tryAt(i + 1);
    });
  };
  tryAt(0);
}

function healCandidates() {
  const st = readState();
  // 候选必须已经在池子里：主出口组的成员只有 state.selected（buildConfig 里 mainList = ordered(sel, head)），
  // 池外节点 PUT /proxies/主出口 必然 400，池内全挂时自愈会一个都切不过去。
  // 池内先试独立入口（直播/登录靠它们），其余按实测延迟从低到高补。
  const res = readRes();
  const d = n => (res[n] && res[n].delay > 0) ? res[n].delay : 99999;
  const indep = st.selected.filter(n => INDEPENDENT[n]).sort((a, b) => d(a) - d(b));
  const rest = st.selected.filter(n => !INDEPENDENT[n]).sort((a, b) => d(a) - d(b));
  return indep.concat(rest).filter(validName).slice(0, 6);
}

function heal(cb) {
  const steps = [];
  let orig = '';
  try { orig = readState().head[G_MAIN] || ''; } catch (x) {}
  if (!validName(orig)) { try { orig = readState().selected[0] || ''; } catch (x) {} }
  const done = (ok, extra) => {
    log('heal ' + (ok ? 'ok' : 'failed') + ' :: ' + steps.join(' | '));
    cb(Object.assign({ ok: ok, steps: steps }, extra || {}));
  };
  quickProbe(ok => {
    if (ok) { steps.push('网络本来是通的，没动任何设置'); return done(true); }
    steps.push('代理不通，正在重启核心');
    execFile(PS_EXE, ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(DIR, '_restart_core.ps1')], { timeout: 30000 }, () => {
      setTimeout(() => quickProbe(ok2 => {
        if (ok2) { steps.push('重启核心后已恢复'); return done(true); }
        const list = healCandidates();
        if (!list.length) { steps.push('没有可切换的节点'); return done(false); }
        const tryOne = i => {
          if (i >= list.length) {
            steps.push('所有出口都不通：请检查网线/路由器，或机场是否到期');
            if (orig && validName(orig)) {
              setGroup(G_MAIN, orig, () => { persistHead(true); });
              steps.push('已切回原来的 ' + orig);
            }
            return done(false);
          }
          const nm = list[i];
          setGroup(G_MAIN, nm, (e, code) => {
            if (e || code !== 204) { steps.push(nm + ' 切不过去'); return tryOne(i + 1); }
            setTimeout(() => quickProbe(ok3 => {
              if (ok3) {
                steps.push('换到 ' + nm + ' 后恢复');
                try { const st = readState(); const h = Object.assign({}, st.head); h[G_MAIN] = nm; saveState(st.selected, h, st.mode); } catch (x) {}
                persistHead(true);
                return done(true, { now: nm });
              }
              steps.push(nm + ' 仍不通'); tryOne(i + 1);
            }), 1200);
          });
        };
        tryOne(0);
      }), 6000);
    });
  });
}

function probe(cb) {
  // 1) 控制口活着
  api('GET', '/version', null, (e, code) => {
    if (e || code !== 200) { log('probe control api failed code=' + code + (e ? ' err=' + e.message : '')); return cb(false); }
    // 2) 真流量要能通（两次机会）；全挂了就回滚，别留一份能启动但没网的配置
    //    必须用 quickProbe：TEST_URL(gstatic) 被分流规则指到「登录出口」，主出口坏掉时它照样通
    let attempt = 0;
    const tryTraffic = () => {
      attempt++;
      quickProbe(ok => {
        if (ok) return cb(true);
        log('traffic probe attempt ' + attempt + ' failed');
        if (attempt < 2) { setTimeout(tryTraffic, 1500); return; }
        cb(false);
      });
    };
    tryTraffic();
  });
}

function selNamesFor(g) {
  const st = readState();
  if (g === G_MAIN) return st.selected.slice();
  const live = st.selected.filter(n => INDEPENDENT[n]);
  const indep = allNames().filter(n => INDEPENDENT[n]);
  return (live.length ? live : (indep.length ? indep : st.selected)).slice(0, 4);
}

function testDelay(name, cb, timeoutMs) {
  const to = Math.max(1000, Math.min(15000, timeoutMs || 5000));
  api('GET', '/proxies/' + encodeURIComponent(name) + '/delay?url=' + encodeURIComponent(TEST_URL) + '&timeout=' + to, null, (e, code, body) => {
    if (e) return cb({ error: 'mihomo unreachable', kind: 'control', delay: -1 });
    let d = -1, msg = '';
    try { const j = JSON.parse(body || '{}'); if (typeof j.delay === 'number') d = j.delay; msg = String(j.message || j.error || '').slice(0, 80); } catch (err) {}
    if (d > 0) return cb({ delay: d, kind: 'ok' });
    // mihomo 对测速超时回 408；其它 4xx/5xx 是节点本身失败。以前统一压成 -1，分不清「超时」和「真死」
    const kind = (code === 408 || code === 504) ? 'timeout' : 'fail';
    cb({ delay: -1, kind: kind, code: code, reason: msg });
  }, to + 2000);
}

function setGroup(g, name, cb) { api('PUT', '/proxies/' + encodeURIComponent(g), { name: name }, cb); }

// 把当前选择写回配置文件（不热重载，不影响正在看的视频）；只在没有别的操作时执行
function persistHead(force, tries) {
  if (!force && (applying || busy)) {
    tries = (tries || 0) + 1;
    if (tries <= 60) { setTimeout(() => persistHead(false, tries), 1000); log('persistHead deferred (busy)'); }
    else log('persistHead skipped (busy)');
    return;
  }
  const tmp = CFG + '.sel.' + process.pid + '.' + Date.now();
  try {
    const st = readState();
    const text = buildConfig(st.selected, st.mode);
    if (!text) return;
    fs.writeFileSync(tmp, text);
  } catch (e) { log('persistHead failed: ' + e.message); try { fs.unlinkSync(tmp); } catch (x) {} return; }
  // 不能直接 rename：rules.json / nodes.json 在上次成功应用之后被改过的话，
  // 这里会把一份内核拒绝的配置写成唯一生效文件，核心下次重启直接起不来（只剩 .lastgood 兜底）。
  checkConfig(tmp, bad => {
    try {
      if (!bad) { fs.renameSync(tmp, CFG); log('config rewritten to persist selection'); }
      else log('persistHead skipped: generated config invalid');
    } catch (e) { log('persistHead rename failed: ' + e.message); }
    try { fs.unlinkSync(tmp); } catch (e) {}
  });
}

function speedOne(name, cb) {
  setGroup(G_TEST, name, (e, code) => {
    if (e || code !== 204) return cb({ error: 'switch failed' });
    execFile(CURL_EXE, ['-s', '--noproxy', noproxyFor(true), '--max-time', '6', '-x', 'http://127.0.0.1:' + SPEED_PORT,
      '-o', 'NUL', '-w', '%{size_download} %{time_total}', SPEED_URL],
      { timeout: 20000 }, (err, stdout) => {
        const parts = String(stdout || '').trim().split(/\s+/);
        const bytes = parseInt(parts[0] || '0', 10) || 0;
        const secs = parseFloat(parts[1] || '0') || 0;
        // 测速期间如果配置被重载，G_TEST 会被重置成别的节点，这条数据不能算
        api('GET', '/proxies/' + encodeURIComponent(G_TEST), null, (e2, c2, b2) => {
          let now = '';
          try { now = String(JSON.parse(b2 || '{}').now || ''); } catch (x) {}
          if (now && now !== name) return cb({ error: 'switch raced' });
          if (bytes < 200000 || secs <= 0) return cb({ error: 'no data' });
          cb({ mbps: Math.round(bytes * 8 / secs / 1e6 * 10) / 10, bytes: bytes, secs: Math.round(secs * 10) / 10 });
        });
      });
  });
}

/* 速度测试共用「测速出口」这个组，必须串行；所有入口都排这条队，避免互相把出口切来切去 */
const speedQ = []; let speedBusy = false;
function speedOneQ(name, cb) { speedQ.push({ name: name, cb: cb }); pumpSpeedQ(); }
function pumpSpeedQ() {
  if (speedBusy) return;
  const job = speedQ.shift();
  if (!job) return;
  speedBusy = true;
  speedOne(job.name, r => {
    speedBusy = false;
    // 回调里可能写 results.json 失败，不能让它把整条测速队列卡死
    try { job.cb(r); } catch (e) { log('speed cb failed: ' + (e && e.stack || e)); }
    pumpSpeedQ();
  });
}

function poolConcurrent(items, limit, worker, done) {
  let i = 0, active = 0, out = [];
  function next() {
    if (i >= items.length && active === 0) return done(out);
    while (active < limit && i < items.length) {
      const idx = i++, it = items[idx];
      active++;
      worker(it, r => { out[idx] = r; active--; next(); });
    }
  }
  next();
}

/* 延迟探测：按 server 分桶，同一个入口最多 2 路，避免 51 个共入口节点被 8 路并发一起打爆（实测会成批假失败） */
function probeDelays(names, opts, cb) {
  opts = opts || {};
  const perServer = opts.perServer || 2, total = opts.total || 4, timeoutMs = opts.timeout || 5000;
  const out = {}, buckets = {}, keys = [];
  names.forEach(nm => {
    const nd = NODES.find(n => n.name === nm) || {};
    const key = nd.server || nm;
    if (!buckets[key]) { buckets[key] = []; keys.push(key); }
    buckets[key].push(nm);
  });
  const activeByKey = {};
  let active = 0, finished = 0, done = false;
  const totalCount = names.length;
  if (!totalCount) return cb(out);
  function launch() {
    for (let ki = 0; ki < keys.length; ki++) {
      const k = keys[ki];
      while (active < total && buckets[k].length && (activeByKey[k] || 0) < perServer) {
        const nm = buckets[k].shift();
        active++; activeByKey[k] = (activeByKey[k] || 0) + 1;
        testDelay(nm, r => {
          active--; activeByKey[k]--; finished++;
          // 长操作（自动择优在 200+ 节点上能跑十分钟）必须持续刷新看门狗，
          // 否则 busySince 不动，600 秒后 staleBusy 会在操作还在跑的时候强行复位。
          touchOp();
          out[nm] = r;
          try {
            const all = readRes();
            const prev = all[nm] || {};
            all[nm] = (r.delay > 0)
              ? Object.assign({}, prev, { delay: r.delay, delayTs: Date.now(), failKind: '' })
              : Object.assign({}, prev, { delay: -1, failTs: Date.now(), failKind: r.kind || 'fail' });
            saveRes(all);
          } catch (e) {}
          launch();
        }, timeoutMs);
      }
    }
    if (!done && finished >= totalCount) { done = true; cb(out); }
  }
  launch();
}

/* 补测：自动择优只给候选测速，其余节点只有延迟；这里在后台串行把速度补齐。
   测速走独立出口 10840，不碰正在用的主/直播出口；有别的操作时自动让路。 */
const fill = { on: false, queue: [], i: 0, done: 0, fail: 0, startedAt: 0 };
let fillTimer = null;
let fillEpoch = 0;
let batchBusy = false;
function fillStatus() {
  return { on: fill.on, done: fill.done, fail: fill.fail, total: fill.queue.length, left: Math.max(0, fill.queue.length - fill.i) };
}
function fillStop() {
  fill.on = false;
  fillEpoch++;
  if (fillTimer) { clearTimeout(fillTimer); fillTimer = null; }
}
function fillStart(names) {
  fillStop();
  let rec = {};
  try { rec = readRes(); } catch (e) {}
  const list = (names && names.length ? names : allNames()).filter(nm => {
    if (!validName(nm)) return false;
    const r = rec[nm] || {};
    if (!(typeof r.delay === 'number' && r.delay > 0)) return false;
    const fresh = typeof r.mbps === 'number' && r.mbps > 0 && (Date.now() - (r.mbpsTs || 0) < 6 * 3600 * 1000);
    return !fresh;
  });
  if (!list.length) return { ok: true, total: 0, note: '能连的节点都已有速度数据' };
  fill.on = true; fill.queue = list; fill.i = 0; fill.done = 0; fill.fail = 0; fill.startedAt = Date.now();
  fillEpoch++;
  const ep = fillEpoch;
  log('speedfill start ' + list.length);
  fillTimer = setTimeout(() => fillTick(ep), 1500);
  return { ok: true, total: list.length };
}
function fillTick(ep) {
  fillTimer = null;
  if (!fill.on || (ep && ep !== fillEpoch)) return;
  if (busy || applying) { fillTimer = setTimeout(() => fillTick(ep), 4000); return; }
  if (fill.i >= fill.queue.length) { fill.on = false; log('speedfill done ok=' + fill.done + ' fail=' + fill.fail); return; }
  const nm = fill.queue[fill.i++];
  speedOneQ(nm, r => {
    if (r.error) {
      fill.fail++;
      try { const all = readRes(); all[nm] = Object.assign({}, all[nm] || {}, { speedFailTs: Date.now(), speedErr: r.error }); saveRes(all); } catch (e) {}
    } else {
      fill.done++;
      try { const all = readRes(); all[nm] = Object.assign({}, all[nm] || {}, { mbps: r.mbps, mbpsTs: Date.now() }); saveRes(all); } catch (e) {}
    }
    if (ep && ep !== fillEpoch) return;
    fillTimer = setTimeout(() => fillTick(ep), 500);
  });
}

// 国家/地区代码必须按整词匹配：子串匹配会把 Australia / Austria / Russia 判成美国，
// 也会让节点名里随机十六进制串（如 S-ca1f...）碰巧命中 'ca'。
function codeHit(s, code) {
  let i = s.indexOf(code);
  while (i >= 0) {
    const a = i === 0 || !/[a-z0-9]/.test(s[i - 1]);
    const j = i + code.length;
    const b = j >= s.length || !/[a-z0-9]/.test(s[j]);
    if (a && b) return true;
    i = s.indexOf(code, i + 1);
  }
  return false;
}
function geoScore(n) {
  const s = (n.name + ' ' + (n.label || '')).toLowerCase();
  if (codeHit(s, 'jp') || codeHit(s, 'hk') || codeHit(s, 'tyo') || /japan|香港|东京|大阪|日本/.test(s)) return 1;
  if (codeHit(s, 'kr') || codeHit(s, 'tw') || /korea|台湾|台北|韩国|首尔/.test(s)) return 0.9;
  if (codeHit(s, 'sg') || codeHit(s, 'sin') || /singapore|新加坡/.test(s)) return 0.8;
  if (codeHit(s, 'us') || codeHit(s, 'usa') || codeHit(s, 'ca') || codeHit(s, 'lax') || /united states|canada|美国|加拿大|洛杉矶|圣何塞|西雅图/.test(s)) return 0.4;
  return 0.6;
}

function scoreOf(delay, mbps, geo) {
  const d = Math.max(0, Math.min(delay, 900));
  const m = Math.max(0, Math.min(mbps, 800));
  const s = 0.45 * (m / 800) + 0.35 * (1 - d / 900) + 0.20 * geo;
  return Math.round(s * 1000) / 1000;
}

function autopick(want, cb) {
  const gen = beginOp();
  if (!gen) return cb({ error: 'busy' });
  fillStop();
  const finish = r => { endOp(gen); cb(r); };
  const names = allNames();
  const firstPass = next => probeDelays(names, { perServer: 2, total: 4, timeout: 5000 }, () => next());
  const retryPass = next => {
    const rec = readRes();
    const bad = names.filter(nm => !(rec[nm] && rec[nm].delay > 0));
    if (!bad.length) return next();
    log('autopick retry slow/failed nodes: ' + bad.length);
    probeDelays(bad, { perServer: 1, total: 2, timeout: 6500 }, () => next());
  };
  firstPass(() => retryPass(() => {
    const rec = readRes();
    const alive = NODES.filter(n => { const r = rec[n.name] || {}; return typeof r.delay === 'number' && r.delay > 0; });
    // 选测速候选：优先独立入口，再按延迟取 NICE 前几名（避免同一入口过多）
    const direct = alive.filter(n => n.type === 'hysteria2' || n.entry === 'direct').sort((a, b) => rec[a.name].delay - rec[b.name].delay);
    const nice = alive.filter(n => n.entry !== 'direct' && n.type !== 'hysteria2').sort((a, b) => rec[a.name].delay - rec[b.name].delay);
    const cand = direct.slice(0, 8).concat(nice.slice(0, 6));
    if (!cand.length) return finish({ error: 'no alive node' });
    const results = {};
    let k = 0;
    const step = () => {
      if (k >= cand.length) {
        const ranked = cand.map(n => {
          const m = (results[n.name] === undefined ? -1 : results[n.name]);
          const d = rec[n.name].delay;
          return { name: n.name, label: n.label, delay: d, mbps: m, geo: geoScore(n), score: scoreOf(d, m > 0 ? m : 0, geoScore(n)) };
        }).filter(x => x.mbps > 0).sort((a, b) => b.score - a.score);
        if (!ranked.length) return finish({ error: 'no fast node' });
        const picked = [];
        const entryCount = {};
        for (const r of ranked) {
          const nd = NODES.find(n => n.name === r.name) || {};
          const key = nd.server || r.name;
          const cap = INDEPENDENT[r.name] ? 2 : 1;
          entryCount[key] = entryCount[key] || 0;
          if (entryCount[key] >= cap) continue;
          entryCount[key]++;
          picked.push(r.name);
          if (picked.length >= (want || 6)) break;
        }
        applyConfig(picked, res => {
          if (!res.ok) return finish({ error: res.error || 'apply failed', ranked: ranked.slice(0, 10) });
          // 候选只覆盖一小部分节点，剩下的交给后台慢慢补测，表格里的速度列才会逐步填满
          const rest = alive.map(n => n.name).filter(nm => picked.indexOf(nm) < 0);
          const f = fillStart(rest);
          finish({ ok: true, picked: picked, ranked: ranked.slice(0, 10), appliedAt: Date.now(), fill: Object.assign(f, fillStatus()) });
        });
        return;
      }
      const nm = cand[k++].name;
      speedOneQ(nm, r => {
        results[nm] = r.error ? -1 : r.mbps;
        if (!r.error) { const rc = readRes(); rc[nm] = Object.assign({}, rc[nm] || {}, { mbps: r.mbps, mbpsTs: Date.now() }); saveRes(rc); }
        step();
      });
    };
    step();
  }));
}
function body(req, cb) {
  let b = '', over = false;
  req.on('data', d => { if (over) return; b += d; if (b.length > 262144) { over = true; b = ''; } });
  req.on('end', () => { if (over) return cb(new Error('too large')); try { cb(null, JSON.parse(b || '{}')); } catch (e) { cb(e); } });
}

function allowedHost(req) { const h = String(req.headers.host || ''); return h === '127.0.0.1:' + PORT || h === 'localhost:' + PORT; }
// 令牌校验：桌面客户端用 X-Panel 头；网页面板用 HttpOnly Cookie（页面 JS 读不到令牌）
function hasToken(req) {
  if (String(req.headers['x-panel'] || '') === TOKEN) return true;
  const m = /(?:^|;\s*)falcon=([^;]+)/.exec(String(req.headers.cookie || ''));
  return !!m && m[1] === TOKEN;
}

let statusCache = { at: 0, data: null };
function lanIPs() {
  const out = [];
  try {
    const nis = os.networkInterfaces();
    Object.keys(nis).forEach(k => {
      if (/loopback|virtual|vmware|vbox|vethernet|wsl|tap|tun|docker/i.test(k)) return;
      (nis[k] || []).forEach(a => {
        if (a.family !== 'IPv4' || a.internal) return;
        const ip = a.address;
        if (/^198\.1[89]\./.test(ip) || /^169\.254\./.test(ip) || /^100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\./.test(ip)) return;
        if (out.indexOf(ip) < 0) out.push(ip);
      });
    });
  } catch (e) {}
  return out.slice(0, 4);
}
function gatherStatus(cb) {
  if (statusCache.data && Date.now() - statusCache.at < 4000) return cb(statusCache.data);
  let pending = 3, now = '', live = '', on = false;
  const fin = () => {
    if (--pending > 0) return;
    let st = { mode: 'rule', selected: [] };
    try { st = readState(); } catch (e) {}
    let sb = { items: [] };
    try { sb = readSub(); } catch (e) {}
    let lastUp = 0, nextUp = 0, autoH = 24;
    (sb.items || []).forEach(x => {
      if (x.enabled === false) return;
      const iv = Math.max(1, Math.min(720, Number(x.intervalH) || 24));
      autoH = Math.min(autoH, iv);
      const up = Number(x.updated) || 0;
      if (up > lastUp) lastUp = up;
      const nx = (up || Date.now()) + iv * 3600 * 1000;
      if (!nextUp || nx < nextUp) nextUp = nx;
    });
    const d = { proxyOn: on, mode: st.mode, tun: !!st.tun, allowLan: !!st.allowLan, lanIPs: lanIPs(), port: MIXED_PORT, subInfo: readSub().info || null, subLast: lastUp, subNext: nextUp, subIntervalH: autoH, mainNow: now, liveNow: live, busy: busy, pool: st.selected, liveAll: selNamesFor(G_STREAM), patrol: { on: patrol.on, tested: patrol.tested, total: allNames().length }, subs: readSub().items.length, fill: fillStatus() };
    statusCache = { at: Date.now(), data: d };
    cb(d);
  };
  api('GET', '/proxies/' + encodeURIComponent(G_MAIN), null, (e, c, b) => { try { now = JSON.parse(b || '{}').now || ''; } catch (x) {} fin(); });
  api('GET', '/proxies/' + encodeURIComponent(G_STREAM), null, (e, c, b) => { try { live = JSON.parse(b || '{}').now || ''; } catch (x) {} fin(); });
  execFile(REG_EXE, ['query', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings', '/v', 'ProxyEnable'], { timeout: 2000 }, (er, so) => { on = /ProxyEnable\s+REG_DWORD\s+0x1/i.test(String(so || '')); fin(); });
}

let ipCache = { at: 0, data: null };
function ipInfo(cb) {
  if (ipCache.data && Date.now() - ipCache.at < 60000) return cb(ipCache.data);
  execFile(CURL_EXE, ['-s', '--noproxy', noproxyFor(true), '--max-time', '8', '-x', 'http://127.0.0.1:' + MIXED_PORT, 'http://ip-api.com/json/?fields=status,country,regionName,city,query,isp'], { timeout: 12000 }, (e, so) => {
    try { const j = JSON.parse(so || '{}'); if (j && j.query) { ipCache = { at: Date.now(), data: j }; return cb(j); } } catch (x) {}
    cb({ error: 'ip lookup failed' });
  });
}

let netCache = { at: 0, ok: true };
let lastTraffic = { at: 0, down: 0, up: 0 };
function traffic(cb) {
  api('GET', '/connections', null, (e, c, b) => {
    if (e) return cb({ error: 'ctl' });
    let dt = 0, ut = 0, cn = 0;
    try { const j = JSON.parse(b || '{}'); dt = j.downloadTotal || 0; ut = j.uploadTotal || 0; cn = Array.isArray(j.connections) ? j.connections.length : 0; } catch (x) {}
    const now = Date.now();
    const d = { down: 0, up: 0, totalDown: dt, totalUp: ut, conns: cn };
    if (lastTraffic.at && dt >= lastTraffic.down) {
      const sec = Math.max(0.2, (now - lastTraffic.at) / 1000);
      d.down = Math.round((dt - lastTraffic.down) / sec);
      d.up = Math.round((ut - lastTraffic.up) / sec);
    }
    lastTraffic = { at: now, down: dt, up: ut };
    cb(d);
  });
}

// 桌面软件面板的「连接 / 规则」页只读数据。
// 只挑人看得懂的字段，不把内核原始 JSON（一堆 IP、端口、时间戳）倒给界面。
function connList(cb) {
  api('GET', '/connections', null, (e, c, b) => {
    if (e) return cb({ error: '内核连接读取失败' });
    let src = [];
    try { src = (JSON.parse(b || '{}').connections) || []; } catch (x) { return cb({ error: '连接数据解析失败' }); }
    const out = [];
    for (let i = 0; i < src.length && i < 300; i++) {
      const x = src[i] || {}, m = x.metadata || {};
      const host = String(m.host || m.sniffHost || m.remoteDestination || m.destinationIP || '');
      out.push({
        id: String(x.id || ''),
        host: host,
        type: String(m.type || 'TCP').toUpperCase(),
        chain: Array.isArray(x.chains) && x.chains.length ? x.chains[x.chains.length - 1] : 'DIRECT',
        rule: String(x.rule || ''),
        payload: String(x.rulePayload || ''),
        up: Number(x.upload) || 0,
        down: Number(x.download) || 0
      });
    }
    cb({ conns: out, total: src.length });
  });
}
function ruleHits(cb) {
  api('GET', '/rules', null, (e, c, b) => {
    if (e) return cb({ error: '内核规则读取失败' });
    let src = [];
    try { src = (JSON.parse(b || '{}').rules) || []; } catch (x) { return cb({ error: '规则数据解析失败' }); }
    const out = [];
    for (let i = 0; i < src.length && i < 300; i++) {
      const x = src[i] || {}, ex = x.extra || {};
      out.push({
        type: String(x.type || ''),
        payload: String(x.payload || ''),
        proxy: String(x.proxy || ''),
        hits: Number(ex.hitCount) || 0
      });
    }
    cb({ rules: out });
  });
}

const EVENTS = [];
function pushEvent(text) {
  EVENTS.push({ ts: Date.now(), text: text });
  if (EVENTS.length > 50) EVENTS.shift();
  log('event: ' + text);
}

const GUARDF = path.join(PANEL, 'guard.json');
const guard = Object.assign({ on: true, low: 0, lastCheck: 0, mbps: 0, delay: 0 }, readJson(GUARDF, {}));
function saveGuard() { try { writeAtomic(GUARDF, JSON.stringify({ on: guard.on })); } catch (e) {} }
function guardTick() {
  // 只看延迟，不下载测速文件：以前每 180s 拉 100MB，看直播时抢带宽、白耗流量
  if (!guard.on || busy) return;
  let st;
  try { st = readState(); } catch (e) { return; }
  const live = selNamesFor(G_STREAM);
  const cur = st.head[G_STREAM] || live[0];
  if (!cur) return;
  const gen = beginOp();
  if (!gen) return;
  guard.lastCheck = Date.now();
  testDelay(cur, r => {
    // 超时/连不上时 testDelay 返回 {delay:-1, kind:'timeout'|'fail'}，并没有 error 字段。
    // 以前只判 r.error，于是「连不上」会落进 else 分支、把 low 重置为 0，
    // 直播节点抽风到超时反而永远不切换，只有延迟 >1200ms 才会触发。
    const bad = !!(r.error || !(r.delay > 0));
    if (bad) { guard.low++; guard.delay = -1; }
    else { guard.delay = r.delay; guard.low = r.delay > 1200 ? guard.low + 1 : 0; }
    if (guard.low < 2) { endOp(gen); return; }
    const res = readRes();
    const better = live.filter(n => n !== cur).map(n => ({ n: n, d: (res[n] && res[n].delay > 0) ? res[n].delay : 9999 })).sort((a, b) => a.d - b.d)[0];
    if (!better || better.d > 1500) { guard.low = 0; endOp(gen); return; }
    setGroup(G_STREAM, better.n, (e, code) => {
      guard.low = 0;
      if (e || code !== 204) { endOp(gen); return; }
      pushEvent('直播节点 ' + cur + ' 连不上/太慢（' + (bad ? '超时' : r.delay + 'ms') + '），已自动切到 ' + better.n);
      try { const s2 = readState(); const h = Object.assign({}, s2.head); h[G_STREAM] = better.n; saveState(s2.selected, h, s2.mode); } catch (x) {}
      persistHead();
      endOp(gen);
    });
  });
}
setTimeout(guardTick, 90000);
setInterval(guardTick, 180000);
/* 巡逻：每分钟顺手测 2 个节点延迟（不下载、不碰在用流量），全场轮一圈约半小时，评分始终有新鲜数据 */
let patrolIdx = 0;
const patrol = { on: true, tested: 0 };
function patrolTick() {
  if (!patrol.on || busy || fill.on) return;
  const names = allNames();
  if (!names.length) return;
  const batch = [];
  for (let i = 0; i < 2 && i < names.length; i++) { patrolIdx = (patrolIdx + 1) % names.length; batch.push(names[patrolIdx]); }
  let i = 0;
  const step = () => {
    if (i >= batch.length) return;
    const nm = batch[i++];
    testDelay(nm, r => {
      patrol.tested++;
      if (!r.error) { try { const all = readRes(); all[nm] = Object.assign({}, all[nm] || {}, { delay: r.delay, delayTs: Date.now() }); saveRes(all); } catch (e) {} }
      step();
    });
  };
  step();
}
setTimeout(patrolTick, 25000);
setInterval(patrolTick, 60000);
function subsTick() {
  if (busy) return;
  let sub; try { sub = readSub(); } catch (e) { return; }
  const now = Date.now();
  const due = sub.items.filter(x => x.enabled !== false && (!x.updated || (now - x.updated > x.intervalH * 3600 * 1000) || (x.lastErr && x.lastTry && now - x.lastTry > 600000)));
  if (!due.length) return;
  const gen = beginOp(); if (!gen) return;
  log('subs auto update ' + due.length + ' of ' + sub.items.length);
  try {
    refreshSubs({}, r => { endOp(gen); if (!r || !r.ok) log('subs auto update failed: ' + ((r && r.error) || '')); });
  } catch (e) {
    endOp(gen);
    log('subs auto update error: ' + (e && e.message || e));
  }
}
setTimeout(subsTick, 180000);
setInterval(subsTick, 60000);

const server = http.createServer((req, res) => {
  try {
    const u = new URL(req.url, 'http://127.0.0.1');
    let replied = false;
    const json = (o, code) => { if (replied || res.writableEnded) return; replied = true; res.writeHead(code || 200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' }); res.end(JSON.stringify(o)); };
    if (!allowedHost(req)) return json({ error: 'bad host' }, 403);
    const origin = String(req.headers.origin || '');
    if (origin && origin !== 'http://127.0.0.1:' + PORT && origin !== 'http://localhost:' + PORT) return json({ error: 'bad origin' }, 403);
    const mutating = req.method === 'POST' || u.pathname === '/api/test' || u.pathname === '/api/speed';
    if (mutating && !hasToken(req)) return json({ error: 'missing token' }, 403);

    // 只提供 API，不再提供网页界面：用户只用桌面软件面板。
    // 令牌继续走 X-Panel 头鉴权；原 HttpOnly Cookie 只服务于已删除的网页前端。
    if (u.pathname === '/api/overview') {
      return gatherStatus(d => {
        const st = readState(); const res = readRes();
        // 局域网口令只在带令牌时下发：网页面板与桌面客户端都会带令牌
        const authed = hasToken(req);
        json(Object.assign({}, d, { busy: busy,
          lanOn: !!st.allowLan, lanUser: st.allowLan ? 'falcon' : '',
          lanPass: (st.allowLan && authed) ? SECRET : '',
          nodes: NODES.map(n => { const r = res[n.name] || {}; return { name: n.name, label: n.label, entry: n.entry, type: n.type, manual: !!n.manual, hasLink: !!n.link, sel: st.selected.indexOf(n.name) >= 0, delay: (typeof r.delay === 'number' ? r.delay : null), mbps: (typeof r.mbps === 'number' ? r.mbps : null), delayTs: r.delayTs || 0, mbpsTs: r.mbpsTs || 0 }; }) }));
      });
    }
    if (u.pathname === '/api/mode' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const m = String((b && b.mode) || '');
        if (['rule', 'global', 'direct'].indexOf(m) < 0) return json({ error: 'bad mode' }, 400);
        const st = readState();
        if (st.mode === m) return json({ ok: true, mode: m, unchanged: true });
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        applyConfig(st.selected, r => {
          endOp(gen);
          if (!r.ok) return json(r, 500);
          log('mode -> ' + m);
          json({ ok: true, mode: m, status: r.status, members: r.members });
        }, m);
      });
    }
    if (u.pathname === '/api/tun' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const on = !!(b && b.on);
        const st = readState();
        if (!!st.tun === on) return json({ ok: true, tun: on, unchanged: true });
        // TUN 需要管理员权限创建虚拟网卡。开启时内核是提权启动的，
        // 之后普通权限的 _restart_core.ps1 根本杀不掉它（拒绝访问被 -ErrorAction 吞掉），
        // 于是关闭 TUN 时旧内核继续带着 TUN 跑、探测又过，接口还会报「已关闭」。
        // 所以「关 TUN」同样必须提权：只要当前跑着的内核可能是提权的，就走 -Elevated。
        const needElevate = (on || st.tun) && !isAdmin();
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        saveState(st.selected, null, null, on);
        applyConfig(st.selected, ar => {
          if (!ar.ok) { endOp(gen); saveState(st.selected, null, null, !on); return json(ar, 400); }
          log('tun -> ' + on + (needElevate ? ' (elevated)' : ''));
          const psArgs = ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(DIR, '_restart_core.ps1')];
          if (needElevate) psArgs.push('-Elevated');
          execFile(PS_EXE, psArgs, { timeout: 120000 }, (e3, so3, se3) => {
            // 脚本退出码 2 = 提权启动失败（通常是用户取消了 UAC 弹窗）
            let elevatedFailed = false;
            try { elevatedFailed = (e3 && Number(e3.code) === 2); } catch (x) { }
            // fin 保证只收尾一次：重试的 setTimeout 原来写在 left<=0 分支外面，
            // 回滚做完还会再排一次 tryProbe(-1)，于是每轮都重跑 buildConfig + 校验 + 写配置，永远停不下来。
            let fin = false;
            const tryProbe = left => {
              if (fin) return;
              probe(rp => {
                if (fin) return;
                if (rp) { fin = true; endOp(gen); return json({ ok: true, tun: on, restarted: true }); }
                if (left <= 0) {
                  fin = true;
                  saveState(st.selected, null, null, !on);
                  let cfgTxt = '';
                  try { cfgTxt = buildConfig(st.selected); } catch (e) { cfgTxt = ''; }
                  const finishRb = () => {
                    endOp(gen);
                    json({ error: elevatedFailed ? 'TUN 没能启动：你取消了管理员授权弹窗，或当前账户没有提权权限。已把开关复原；也可以先用「系统代理」模式，它不需要管理员权限。' : (needElevate ? 'TUN 没能启动：内核没有权限创建虚拟网卡。已把开关复原；也可以先用「系统代理」模式，它不需要管理员权限。' : '已切换，但代理没起来，已把开关复原，点一键修好'), tun: !on }, 502);
                  };
                  if (!cfgTxt) return finishRb();
                  const tmpCfg = CFG + '.rb.' + process.pid + '.' + Date.now();
                  try { fs.writeFileSync(tmpCfg, cfgTxt); } catch (e) { return finishRb(); }
                  checkConfig(tmpCfg, bad => {
                    try { if (!bad) writeAtomic(CFG, cfgTxt); else log('tun rollback skipped: config invalid'); } catch (e) { log('tun rollback write failed: ' + e.message); }
                    try { fs.unlinkSync(tmpCfg); } catch (e) {}
                    finishRb();
                  });
                  return;
                }
                setTimeout(() => tryProbe(left - 1), 4000);
              });
            };
            setTimeout(() => tryProbe(3), 5000);
          });
        });
      });
    }
    if (u.pathname === '/api/rules') {
      if (req.method !== 'POST') return json({ ok: true, rules: readRules(), types: RULE_TYPES, targets: ruleTargets() });
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const list = (b && b.rules) || [];
        if (!Array.isArray(list) || list.length > 300) return json({ error: '规则最多 300 条' }, 400);
        const clean = [];
        for (let i = 0; i < list.length; i++) {
          const r = list[i] || {};
          if (!validRule(r)) return json({ error: '第 ' + (i + 1) + ' 条不合法：要写成「类型,值,出口」' }, 400);
          clean.push({ type: String(r.type).toUpperCase(), value: String(r.value).trim(), target: String(r.target) });
        }
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        const oldRules = readRules();
        // 写盘失败不能吞：吞了界面会显示「规则已生效」，重启后规则全丢。
        try { writeAtomic(RULESF, JSON.stringify(clean, null, 2)); }
        catch (e) { endOp(gen); return json({ error: '规则保存失败：' + safeErr(e.message) }, 500); }
        log('rules saved ' + clean.length);
        applyConfig(readState().selected, r => {
          endOp(gen);
          if (!r.ok) {
            // 应用失败时运行中的配置还是旧的，磁盘上的规则必须跟着回退，否则两边不一致。
            try { writeAtomic(RULESF, JSON.stringify(oldRules, null, 2)); } catch (e) { log('rules rollback failed: ' + e.message); }
            return json(r, 400);
          }
          json({ ok: true, rules: clean, members: r.members });
        });
      });
    }
    if (u.pathname === '/api/subs') {
      const out = { ok: true, items: subsPub(), count: NODES.length, updated: readSub().updated || 0, info: readSub().info || null };
      // 桌面客户端要能编辑完整链接，只有本机带令牌才给原文
      if (u.searchParams.get('full') === '1' && hasToken(req)) out.urls = readSub().items.map(x => x.url);
      return json(out);
    }
    if (u.pathname === '/api/subs/sync' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const list = Array.isArray(b && b.urls) ? b.urls : [];
        if (list.length > 20) return json({ error: '订阅最多 20 条' }, 400);
        const urls = [];
        for (let i = 0; i < list.length; i++) {
          const v = String(list[i] || '').trim();
          if (!v) continue;
          const chk = safeSubUrl(v);
          if (chk.bad) return json({ error: chk.reason === 'private' ? ('第 ' + (i + 1) + ' 行地址不能指向本机或内网') : ('第 ' + (i + 1) + ' 行链接不对，要以 http:// 或 https:// 开头') }, 400);
          if (urls.indexOf(chk.url) < 0) urls.push(chk.url);
        }
        const sub = readSub();
        const old = sub.items;
        if (!urls.length) {
          NODES.forEach(n => { n.manual = true; });
          try { writeAtomic(NODES_FILE, JSON.stringify(NODES, null, 2)); } catch (e) {}
          sub.items = []; sub.names = [];
          saveSub(sub);
          log('subs cleared, kept nodes as manual');
          return json({ ok: true, items: 0, kept: NODES.length });
        }
        const next = urls.map((url, i) => {
          const ex = old.filter(x => x.url === url)[0];
          if (ex) return ex;
          return { id: 's' + Date.now().toString(36) + i, url: url, name: '订阅 ' + (i + 1), intervalH: 24, updated: 0, lastTry: 0, lastErr: '', enabled: true };
        });
        const gen = beginOp();
        if (!gen) return json({ error: '后台正忙，稍后再试' }, 409);
        log('subs sync ' + urls.length);
        refreshSubs({ items: next }, r => { endOp(gen); json(r, r.ok ? 200 : 502); });
      });
    }
    if (u.pathname === '/api/subs/add' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const url = String((b && b.url) || '').trim();
        const chk = safeSubUrl(url);
        if (chk.bad) return json({ error: chk.reason === 'private' ? '订阅地址不能指向本机或内网地址' : '订阅地址要以 http:// 或 https:// 开头' }, 400);
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        log('sub add ' + maskSub(url));
        refreshSubs({ url: chk.url, name: b && b.name, intervalH: b && b.intervalH }, r => { endOp(gen); json(r, r.ok ? 200 : 502); });
      });
    }
    if (u.pathname === '/api/subs/del' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const id = String((b && b.id) || '');
        const sub = readSub();
        const before = sub.items.length;
        sub.items = sub.items.filter(x => x.id !== id);
        if (sub.items.length === before) return json({ error: '没有这个订阅' }, 404);
        if (!sub.items.length) {
          NODES.forEach(n => { n.manual = true; });
          try { writeAtomic(NODES_FILE, JSON.stringify(NODES, null, 2)); } catch (e) {}
          sub.names = [];
          saveSub(sub);
          log('sub removed, kept nodes as manual');
          return json({ ok: true, items: 0, kept: NODES.length });
        }
        saveSub(sub);
        const gen = beginOp();
        if (!gen) return json({ ok: true, items: sub.items.length, note: '已删除，正在忙，稍后自动更新' });
        refreshSubs({}, r => { endOp(gen); json(r, r.ok ? 200 : 502); });
      });
    }
    if (u.pathname === '/api/subs/update' && req.method === 'POST') {
      const gen = beginOp();
      if (!gen) return json({ error: 'busy' }, 409);
      log('subs manual update');
      return refreshSubs({}, r => { endOp(gen); json(r, r.ok ? 200 : 502); });
    }
    if (u.pathname === '/api/sub') {
      if (req.method !== 'POST') {
        const items = subsPub();
        return json({ ok: true, hasUrl: items.length > 0, url: items.length ? items[0].url : '', updated: readSub().updated || 0, info: readSub().info || null, count: NODES.length, items: items.length });
      }
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const url = String((b && b.url) || '').trim() || readSub().url;
        const chk = safeSubUrl(url);
        if (chk.bad) return json({ error: chk.reason === 'private' ? '订阅地址不能指向本机或内网地址' : '订阅地址要以 http:// 或 https:// 开头' }, 400);
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        log('sub import requested ' + maskSub(url));
        refreshSubs({ url: chk.url }, r => { endOp(gen); json(r, r.ok ? 200 : 502); });
      });
    }
    if (u.pathname === '/api/net') {
      if (Date.now() - netCache.at < 5000) return json({ ok: netCache.ok });
      return quickProbe(ok => { netCache = { at: Date.now(), ok: ok }; json({ ok: ok }); });
    }
    if (u.pathname === '/api/heal' && req.method === 'POST') {
      const gen = beginOp();
      if (!gen) return json({ error: 'busy' }, 409);
      log('heal requested');
      return heal(r => { endOp(gen); json(r, r.ok ? 200 : 502); });
    }
    if (u.pathname === '/api/ipinfo') {
      return ipInfo(d => json(d, d && d.error ? 502 : 200));
    }
    if (u.pathname === '/api/traffic') {
      return traffic(d => json(d));
    }
    if (u.pathname === '/api/events') {
      const since = Number(u.searchParams.get('since') || 0) || 0;
      return json({ events: EVENTS.filter(x => x.ts > since) });
    }
    if (u.pathname === '/api/conns') { return connList(d => json(d)); }
    if (u.pathname === '/api/rules-live') { return ruleHits(d => json(d)); }
    if (u.pathname === '/api/guard') {
      if (req.method === 'POST') {
        return body(req, (err, b) => {
          if (err) return json({ error: 'bad json' }, 400);
          guard.on = !!(b && b.on);
          saveGuard();
          log('guard -> ' + guard.on);
          json({ ok: true, on: guard.on });
        });
      }
      return json({ on: guard.on, mbps: guard.mbps, lastCheck: guard.lastCheck, low: guard.low });
    }
    if (u.pathname === '/api/nodes') {
      return json({ nodes: NODES.map(pubNode), selected: readState().selected, results: readRes() });
    }
    if (u.pathname === '/api/nodes/add' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const text = String((b && (b.link || b.text)) || '').trim();
        if (!text) return json({ error: '先把节点链接粘进来' }, 400);
        const lines = text.split(/\r?\n/).map(x => x.trim()).filter(Boolean).slice(0, 50);
        const onlyName = lines.length === 1 ? String((b && b.name) || '').trim().slice(0, 40) : '';
        let added = 0, dup = 0; const bad = [];
        for (const ln of lines) {
          let n = null;
          try { n = parseSubLine(ln); } catch (e) { n = null; }
          if (!n || n.bad || n.unsupported) { bad.push(ln.slice(0, 48)); continue; }
          // 同一 server:port 上可以并存多个凭据不同的节点（常见于多用户落地），
          // 只比地址会把第二个误判成重复。
          const cred = n.pw || n.uuid || '';
          if (NODES.some(x => x.type === n.type && x.server === n.server && Number(x.port) === Number(n.port) && (x.pw || x.uuid || '') === cred)) { dup++; continue; }
          if (onlyName) n.label = onlyName;
          n.manual = true; n.entry = 'direct'; n.link = ln;
          n.name = 'M-' + crypto.randomBytes(4).toString('hex');
          NODES.push(n); INDEPENDENT[n.name] = true; added++;
        }
        if (!added) return json({ error: bad.length ? ('没认出这个链接：' + bad[0]) : '这些节点已经存在了', added: 0, dup: dup, bad: bad.length }, 400);
        try { writeAtomic(NODES_FILE, JSON.stringify(NODES, null, 2)); } catch (e) { log('nodes write failed: ' + e.message); return json({ error: '保存节点失败' }, 500); }
        log('nodes add: ' + added + ' dup=' + dup + ' bad=' + bad.length);
        // 新节点还没进运行中的配置，不重载的话对它的「测延迟/测速」一律 404。
        const st = readState();
        if (st.selected.length) applyConfig(st.selected, r => { if (!r.ok) log('nodes add reapply failed: ' + r.error); });
        json({ ok: true, added: added, dup: dup, bad: bad.length });
      });
    }
    if (u.pathname === '/api/nodes/remove' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const nm = String((b && b.name) || '');
        const i = NODES.findIndex(x => x.name === nm);
        if (i < 0) return json({ error: '没有这个节点' }, 404);
        if (!NODES[i].manual) return json({ error: '这个节点来自订阅，请到「订阅规则」里删订阅' }, 400);
        // 必须在 splice 之前读状态：readState() 会用 validName 过滤 selected，
        // 节点删掉之后它已经不在 st.selected 里，后面再比长度恒为相等，
        // wasInPool 永远是 false，运行中的内核和 config.yaml 会继续引用一个已删除的节点。
        const before = readState();
        const wasInPool = before.selected.indexOf(nm) >= 0;
        NODES.splice(i, 1);
        delete INDEPENDENT[nm];
        try { writeAtomic(NODES_FILE, JSON.stringify(NODES, null, 2)); } catch (e) { return json({ error: '保存失败' }, 500); }
        const all = readRes(); if (all[nm]) { delete all[nm]; saveRes(all); }
        // 删掉的节点要从池子和各组 head 里摘掉，否则配置里仍引用它、界面还显示它已勾选。
        const head = Object.assign({}, before.head);
        Object.keys(head).forEach(g => { if (head[g] === nm) delete head[g]; });
        const sel = before.selected.filter(x => x !== nm);
        saveState(sel, head, before.mode, before.tun, before.allowLan);
        log('node removed: ' + nm + (wasInPool ? ' (was in pool)' : ''));
        if (sel.length) applyConfig(sel, r => { if (!r.ok) log('nodes remove reapply failed: ' + r.error); });
        json({ ok: true });
      });
    }
    if (u.pathname === '/api/nodes/rename' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const nm = String((b && b.name) || '');
        const label = String((b && b.label) || '').trim().slice(0, 40);
        const n = NODES.filter(x => x.name === nm)[0];
        if (!n) return json({ error: '没有这个节点' }, 404);
        if (!n.manual) return json({ error: '订阅来的节点改不了名，下次更新会被覆盖' }, 400);
        if (!label) return json({ error: '名字不能为空' }, 400);
        n.label = label;
        try { writeAtomic(NODES_FILE, JSON.stringify(NODES, null, 2)); } catch (e) { return json({ error: '保存失败' }, 500); }
        log('node renamed: ' + nm + ' -> ' + label);
        json({ ok: true, label: label });
      });
    }
    if (u.pathname === '/api/nodes/link') {
      if (!hasToken(req)) return json({ error: 'missing token' }, 403);
      const nm = String(u.searchParams.get('name') || '');
      const n = NODES.filter(x => x.name === nm)[0];
      if (!n) return json({ error: '没有这个节点' }, 404);
      if (!n.link) return json({ error: '这个节点没有保存原始链接' }, 400);
      return json({ ok: true, link: n.link });
    }
    // 局域网凭据单独走带令牌的接口，避免无鉴权接口泄露口令
    if (u.pathname === '/api/lan/credential') {
      if (!hasToken(req)) return json({ error: 'missing token' }, 403);
      const st = readState();
      if (!st.allowLan) return json({ ok: true, on: false });
      return json({ ok: true, on: true, user: 'falcon', pass: SECRET, port: MIXED_PORT, ips: lanIPs() });
    }
    if (u.pathname === '/api/subs/interval' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const h = Math.max(1, Math.min(720, Number(b && b.h) || 0));
        if (!h) return json({ error: '间隔不对' }, 400);
        const sub = readSub();
        if (!sub.items.length) return json({ error: '还没有订阅' }, 400);
        sub.items.forEach(x => { x.intervalH = h; });
        saveSub(sub);
        log('subs interval -> ' + h + 'h');
        json({ ok: true, intervalH: h });
      });
    }
    if (u.pathname === '/api/lan' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const on = !!(b && b.on);
        const st = readState();
        if (!!st.allowLan === on) return json({ ok: true, allowLan: on, ips: lanIPs(), port: MIXED_PORT, unchanged: true });
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        saveState(st.selected, null, null, st.tun, on);
        applyConfig(st.selected, ar => {
          endOp(gen);
          if (!ar.ok) { saveState(st.selected, null, null, st.tun, !on); return json(ar, 400); }
          log('allow-lan -> ' + on);
          json({ ok: true, allowLan: on, ips: lanIPs(), port: MIXED_PORT });
        });
      });
    }
    if (u.pathname === '/api/conns/kill' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const id = String((b && b.id) || '');
        api('DELETE', '/connections' + (id ? '/' + encodeURIComponent(id) : ''), null, (e2, c2, b2) => {
          if (e2) return json({ error: '断开失败' }, 502);
          json({ ok: true });
        });
      });
    }

    if (u.pathname === '/api/test') {
      const name = u.searchParams.get('name');
      if (!validName(name)) return json({ error: 'unknown node' }, 400);
      return testDelay(name, r => {
        if (r.error) return json(r, 502);
        const all = readRes(); all[name] = Object.assign({}, all[name] || {}, { delay: r.delay, delayTs: Date.now() }); saveRes(all);
        json(r);
      });
    }
    if (u.pathname === '/api/speed') {
      const name = u.searchParams.get('name');
      if (!validName(name)) return json({ error: 'unknown node' }, 400);
      const gen = beginOp();
      if (!gen) return json({ error: 'busy' }, 409);
      return speedOneQ(name, r => {
        endOp(gen);
        if (r.error) return json(r, 502);
        const all = readRes(); all[name] = Object.assign({}, all[name] || {}, { mbps: r.mbps, mbpsTs: Date.now() }); saveRes(all);
        json(r);
      });
    }
    if (u.pathname === '/api/speedfill') {
      if (req.method !== 'POST') return json({ ok: true, status: fillStatus() });
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        if (b && b.stop) { fillStop(); return json({ ok: true, status: fillStatus() }); }
        const names = (b && Array.isArray(b.names)) ? b.names.filter(validName) : null;
        const r = fillStart(names);
        json(Object.assign({ ok: true }, r, { status: fillStatus() }));
      });
    }
    if (u.pathname === '/api/speedbatch' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const names = (b && b.names) || [];
        if (!Array.isArray(names) || !names.length || names.length > 60) return json({ error: 'bad names' }, 400);
        if (names.some(n => !validName(n))) return json({ error: 'unknown node' }, 400);
        if (batchBusy) return json({ error: 'busy' }, 409);
        batchBusy = true;
        const out = {}; let i = 0;
        const step = () => {
          // 回调里一旦抛异常，batchBusy 会永久停在 true，之后所有批量测速都只回 409。
          try {
            if (i >= names.length) { batchBusy = false; return json({ results: out }); }
            const nm = names[i++];
            speedOneQ(nm, r => {
              try {
                out[nm] = r.error ? null : r.mbps;
                if (!r.error) { const all = readRes(); all[nm] = Object.assign({}, all[nm] || {}, { mbps: r.mbps, mbpsTs: Date.now() }); saveRes(all); }
              } catch (e) { out[nm] = null; log('speedbatch save failed: ' + e.message); }
              step();
            });
          } catch (e) {
            batchBusy = false;
            log('speedbatch aborted: ' + e.message);
            try { json({ error: '测速中断：' + safeErr(e.message) }, 500); } catch (x) {}
          }
        };
        step();
      });
    }
    if (u.pathname === '/api/apply' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const sel = (b && b.selected) || [];
        if (!Array.isArray(sel) || !sel.length) return json({ error: 'must select at least one node' }, 400);
        if (sel.length > 60) return json({ error: 'too many' }, 400);
        if (sel.some(n => !validName(n))) return json({ error: 'unknown node' }, 400);
        const gen = beginOp();
        if (!gen) return json({ error: 'busy' }, 409);
        applyConfig(sel, r => { endOp(gen); json(r, r.ok ? 200 : 400); });
      });
    }
    if (u.pathname === '/api/autopick' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const want = Math.max(2, Math.min(6, Number((b && b.count) || 4)));
        autopick(want, r => json(r, r.ok ? 200 : 502));
      });
    }
    if (u.pathname === '/api/status') {
      return gatherStatus(d => json(d));
    }
    if (u.pathname === '/api/select' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const g = String((b && b.group) || ''); const nm = String((b && b.name) || '');
        if ([G_MAIN, G_STREAM, G_LOGIN, G_POOL, G_OUT].indexOf(g) < 0 || !validName(nm)) return json({ error: 'bad group or node' }, 400);
        log('select ' + g + ' -> ' + nm);
        if (g === G_MAIN || g === G_STREAM) {
          if (selNamesFor(g).indexOf(nm) < 0) return json({ error: 'node not in group' }, 400);
          return setGroup(g, nm, (e2, code) => {
            if (e2 || code !== 204) { log('select failed ' + g + ' code=' + code + (e2 ? ' ' + e2.message : '')); return json({ ok: false, error: 'switch failed' }, 502); }
            try { const st = readState(); const h = Object.assign({}, st.head); h[g] = nm; saveState(st.selected, h, st.mode); } catch (x) {}
            persistHead();
            json({ ok: true, now: nm });
          });
        }
        setGroup(g, nm, (e2, code) => json({ ok: !e2 && code === 204 }, e2 ? 502 : 200));
      });
    }
    if (u.pathname === '/api/testall' && req.method === 'POST') {
      const gen = beginOp();
      if (!gen) return json({ error: 'busy' }, 409);
      const names = readState().selected.slice();
      log('tray testall start ' + names.length);
      return probeDelays(names, { perServer: 2, total: 3, timeout: 5000 }, out => {
        endOp(gen);
        const ok = Object.keys(out).filter(k => out[k] && out[k].delay > 0).length;
        json({ ok: true, tested: names.length, alive: ok });
      });
    }
    if (u.pathname === '/api/proxy' && req.method === 'POST') {
      return body(req, (err, b) => {
        if (err) return json({ error: 'bad json' }, 400);
        const on = !!(b && b.on);
        log('tray proxy ' + (on ? 'on' : 'off'));
        // 必须用根目录那份 set_proxy.ps1：panel 下曾经还有一份副本，两份改一份就不同步，
        // 这次就是副本没跟上，导致 /api/proxy（网页和托盘的开关代理）一直在跑没修过的旧逻辑，
        // 把用户的绕过列表永久冲掉。全项目统一走根目录一份（Tray.cs / healthcheck.ps1 / uninstall.ps1 早就都是）。
        execFile(PS_EXE, ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(DIR, 'set_proxy.ps1'), '-On', on ? '1' : '0'], { timeout: 15000 }, (e2, so, se) => {
          if (e2) return json({ error: 'proxy toggle failed: ' + String(se || e2.message).slice(0, 150) }, 500);
          json({ ok: true, on: on });
        });
      });
    }
    return json({ error: 'not found' }, 404);
  } catch (e) {
    log('handler error: ' + (e && e.stack || e));
    try { res.writeHead(500); res.end('{"error":"internal"}'); } catch (x) {}
  }
});

process.on('uncaughtException', e => {
  log('uncaught (will exit for supervisor restart): ' + (e && e.stack || e));
  // Node 官方建议：uncaughtException 后状态不可信，记录后主动退出，交给 StartPanel.vbs 退避重启
  try { server.close(); } catch (x) {}
  setTimeout(() => process.exit(1), 300);
});
process.on('unhandledRejection', e => { log('unhandled: ' + (e && e.stack || e)); });

server.on('error', e => {
  log('server error: ' + (e && e.code));
  if (e && e.code === 'EADDRINUSE') { log('panel already running on this port, exit'); process.exit(2); }
  process.exit(1);
});
try { fs.mkdirSync(path.join(DIR, 'logs'), { recursive: true }); } catch (e) {}
// 第一次运行没有配置时，先写一份最小配置，内核才能起来（之后点「应用」会被真正配置覆盖）
function ensureBaseConfig() {
  try {
    if (fs.existsSync(CFG)) return;
    const txt = [
      'mixed-port: ' + MIXED_PORT,
      'external-controller: 127.0.0.1:' + CTL_PORT,
      'secret: "' + SECRET + '"',
      'mode: rule',
      'log-level: warning',
      'proxies: []',
      'proxy-groups: []',
      'rules:',
      '  - MATCH,DIRECT',
      ''
    ].join('\n');
    fs.writeFileSync(CFG, txt, 'utf8');
    log('first run: base config created');
  } catch (e) { log('ensureBaseConfig failed: ' + (e && e.message || e)); }
}

ensureBaseConfig();
// 其余含凭据的文件也收紧权限（节点链接、订阅地址、内核密钥）
[CFG, SUBFILE, NODES_FILE, path.join(DIR, 'proxy_orig.json')].forEach(lockFile);
server.listen(PORT, HOST, () => log('panel v3 listening on ' + HOST + ':' + PORT));
