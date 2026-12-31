// Street Fighter V mod: runs inside the game (Frida). A single script for everything.
//   controls   LB = specials by direction (medium version; with X or A, EX), LT = Critical Art / →V-Skill / ↓V-Trigger / ←V-Reversal or V-Shift, Select = taunt
//   charge     charge characters do not have to wait (1 frame)
//   costumes   on the Arcade SFV path, CPU rivals wear varied costumes and colors (the other paths stay as the game sets them)
//   me         in Arcade, your character too (only the copy used by the fight is changed, never what you chose)
// It modifies no game file and turns itself off in online matches.
'use strict';

const CFG = __CONFIG__;
const log = o => send(o);
const gameModule = Process.enumerateModules()[0], B = gameModule.base, R = v => B.add(v);

// ---------------------------------------------------------------- addresses (Ver. 07.011)
const V = { date: 0x648ad3a4, size: 0x441f000 };
const F = { tick: 0x372d00, packet: 0x7c6d80, online: 0x7b7260, selector: 0x4cb550, held: 0x4ca330, released: 0x4cbc70,
  stage: 0x5c27dd, arcadeRun: 0x5321c0 };
const PROLOGUE = __PROLOGUES__;                      // first bytes of each function, so nothing is touched if the version changes
const G = { names: 0x3a75490, objects: 0x3978730, nObjects: 0x3978738, engine: 0x3d878c8 };

function checkVersion() {
  const e = B.add(B.add(0x3c).readU32());
  if (e.add(8).readU32() !== V.date) return 'date ' + e.add(8).readU32().toString(16);
  for (const k in PROLOGUE) {
    const a = new Uint8Array(R(F[k]).readByteArray(PROLOGUE[k].length));
    if (PROLOGUE[k].some((x, i) => x !== a[i])) return 'function ' + k;
  }
  return null;
}

// ---------------------------------------------------------------- state
const L = [null, null];                            // fighters {f, stats, bcmPtr, x, y, health, max, ca, caMax}
const pad = { facingRight: true, air: false, plan: null, bcm: null, obj: null, byId: null, official: null };
let settings = null, isOnline = false, netState = false, setup = '', frame = 0, lastTick = 0;
const inFight = () => Date.now() - lastTick < 500;

function findSettings() {                         // in case the mod attaches with the match already set up
  for (const o of findObjects(null, 'KWBattleSpec')) {
    const n = o.add(0x28).readPointer();
    if (!n.isNull() && n.add(0x28).readS32() === 1) return n;
    if (!n.isNull() && !settings) settings = n;
  }
  return settings;
}
function checkOnline() {
  let v = false;
  if (!settings) { try { settings = findSettings(); } catch (e) { } }
  try { v = !!settings && settings.add(0x28).readS32() === 1; } catch (e) { settings = null; }
  v = v || netState;                            // double safety: the game's own flag and the type of match
  if (v !== isOnline) {
    isOnline = v;
    log({ ev: v ? 'online' : 'offline', note: v ? 'mod off while it lasts' : 'mod active' });
    if (v) { restoreCharges(); releasePad(); }
  }
}

// ---------------------------------------------------------------- instant charge
const originals = new Map();                      // address -> factory value
function cancelCharge(base, off) {
  const p = base.add(off + 8), k = p.toString();
  if (!originals.has(k)) originals.set(k, { p, v: p.readU16() });
  p.writeU16(1);
}
function restoreCharges() {
  for (const [k, c] of originals) { try { c.p.writeU16(c.v); } catch (e) { } originals.delete(k); }
}

function readTable(p) {
  // real size: up to the last order, move or name
  const nc = p.add(0xc).readU16(), ni = p.add(0xe).readU16(), nm = p.add(0x10).readU16();
  const t = [[p.add(0x14).readU32(), nc, 0x10], [p.add(0x18).readU32(), ni, 0x420], [p.add(0x1c).readU32(), nm, 0x5c], [p.add(0x20).readU32(), nm, 48]];
  let end = 0x40;
  const nk = p.add(0x12).readU16(), ok = p.add(0x24).readU32();                 // and the state lists
  for (let k = 0; ok && k < nk; k++) { const q = p.add(ok + 4 * k).readU32(); if (q) end = Math.max(end, q + 0x10, q + p.add(q + 12).readU32() + 2 * p.add(q + 4).readU32(), ok + 4 * nk); }
  for (const [o, n, size] of t) for (let i = 0; i < n; i++) { const q = p.add(o + 4 * i).readU32(); if (q) end = Math.max(end, q + size, o + 4 * n); }
  for (let trim = 0; trim < 0x420; trim += 0x40) { try { return p.readByteArray(end - trim); } catch (e) { } }
  throw new Error('unreadable table');
}

function newFight(i) {
  const l = L[i];
  if (i === 0) { pad.plan = pad.bcm = pad.obj = null; releasePad(); memo.clear(); }
  if (l.bcmPtr.isNull()) return;
  const bcm = readBCM(readTable(l.bcmPtr));
  if (CFG.charge && !isOnline) {
    let n = 0;
    // only normal direction charges: button charges (Bullhorn, TAP punch...) and level charges (80-120) are respected
    for (const c of bcm.charges) if ((c.dir & 0xf) && !(c.dir & 0x3f0) && c.frames > 1 && c.frames <= 60) { cancelCharge(l.bcmPtr, c.off); n++; }
    if (n) log({ ev: 'charge', player: i + 1, changed: n });
  }
  if (i === 0) {
    pad.bcm = bcm; pad.plan = makePlan(bcm); pad.obj = targets(bcm, pad.plan);
    pad.byId = new Map(bcm.moves.map(m => [m.i, m])); pad.official = officialNames(bcm, pad.plan, pad.obj); check.list = [];
    const n = o => Object.fromEntries(Object.entries(o).map(([k, g]) => [k, [g, ...(g.more || [])].map(x => x.official || x.name).join(' / ')]));
    log({ ev: 'character', who: pad.plan.code || 'unknown: automatic assignments', LB: n(pad.plan.LB), air: n(pad.plan.LBair), CA: pad.plan.CA && pad.plan.CA.name });
  }
}

// ---------------------------------------------------------------- in-game check: expected against actual
// When a move is sent, the action that should start is noted; over the next frames we look at which one really started.
const check = { list: [], passed: 0, failed: 0 }, DEADLINE = 12;
const actionName = (a, i) => {                   // name of an action; if several moves use it, the one that was asked for
  const m = pad.byId.get(i), l = m && m.action === a ? [m] : pad.bcm.moves.filter(x => x.action === a && !NOT_PLAYER.test(x.name));
  const o = l.find(x => pad.official.has(x.i)) || l[0];
  return o ? (pad.official.get(o.i) || 'no official name') + ' [' + o.name + ']' : 'action ' + a;
};
function expectAction(data, m) {
  check.list.push({ data, i: m.i, action: m.action, before: L[0].action, seen: [], t: frame });
  if (check.list.length > 4) check.list.shift();
}
function checkAction(action) {
  check.list = check.list.filter(p => {
    if (action !== p.before && !p.seen.includes(action)) p.seen.push(action);
    const passed = action === p.action;
    if (!passed && frame - p.t < DEADLINE) return true;
    check[passed ? 'passed' : 'failed']++;
    const other = p.seen.find(a => pad.bcm.moves.some(x => x.action === a));   // the first one that is a move of the character
    log({ ev: passed ? 'move' : 'MISMATCH', ...p.data, expected: actionName(p.action, p.i),
          actual: passed ? actionName(p.action, p.i) : other !== undefined ? actionName(other) : 'none (actions ' + (p.seen.join(' ') || action) + ')', total: check.passed + ' ok, ' + check.failed + ' wrong' });
    return false;
  });
}

function hookFight() {
  Interceptor.attach(R(F.tick), {
    onEnter(a) {
      try {
        const f = a[0], i = f.add(0x758).readS32();
        if (i !== 0 && i !== 1) return;
        const comp = f.add(0xc0).readPointer(), stats = comp.add(0x30).readPointer(), cmd = comp.add(0x60).readPointer();
        if (stats.isNull() || cmd.isNull()) return;
        const bcmPtr = cmd.add(0xc8).readPointer();
        lastTick = Date.now();
        let l = L[i];
        if (!l || !l.f.equals(f) || !l.bcmPtr.equals(bcmPtr)) {
          l = L[i] = { f, bcmPtr, stats };
          checkOnline();
          log({ ev: 'fight', player: i + 1, mode: settings ? settings.readS32() : null, online: isOnline });
          if (myDraw) myDraw.used = true;     // the fight started: another costume for the next one
          newFight(i);
        }
        l.stats = stats;
        l.cmd = comp.add(0x20).readPointer().add(0xc8).readPointer();     // this fighter's command recognizer
        l.x = f.add(0x790).readFloat(); l.y = f.add(0x794).readFloat();
        l.health = stats.add(0xc0).readS32() / 65536; l.max = stats.add(0xc4).readS32() / 65536;
        l.ca = stats.add(0xdc).readS32() / 65536; l.caMax = stats.add(0xe0).readS32() / 65536;
        l.action = f.add(0x90c).readS32();
        if (i === 0) {
          frame++;
          if (check.list.length && pad.bcm) checkAction(l.action);
          pad.air = l.y > 0.05;
          const r = L[1];
          if (r && r.x !== undefined && r.x !== l.x) pad.facingRight = l.x < r.x;
          if (frame % 60 === 0) checkOnline();
        }
      } catch (e) { onceEvery('fight', e); }
    }
  });
}

const notices = {};
function onceEvery(where, e) {                        // at most one notice every 5 s per place
  const t = Date.now();
  if (!notices[where] || t - notices[where] > 5000) { notices[where] = t; log({ ev: 'error', where, e: String(e) }); }
}

// ---------------------------------------------------------------- CPU costumes in Arcade
function readText(p) { const d = p.readPointer(), n = p.add(8).readS32(); return d.isNull() || n <= 0 || n > 16 ? '' : d.readUtf16String(n - 1); }
function className(o) {
  const i = o.add(0x10).readPointer().add(0x18).readU32();
  return R(G.names).readPointer().add(8 * (i >>> 14)).readPointer().add(8 * (i & 16383)).readPointer().add(16).readUtf8String();
}
// Who is setting up the fight: ArcadeBattleSetupState, TrainingBattleSetupState, RankMatchSetupState...
function whoSetsUp(stack) {
  for (let k = 0; k < 0x400; k += 8) {
    const p = stack.add(k).readPointer();
    if (p.compare(ptr('0x10000000000')) < 0 || p.compare(ptr('0x7ff000000000')) > 0 || p.and(7).toInt32()) continue;
    try {
      const vt = p.readPointer();
      if (vt.compare(B) < 0 || vt.compare(B.add(V.size)) > 0) continue;
      const n = className(p);
      if (/State$|State_/.test(n)) return n;
    } catch (e) { }
  }
  return '';
}
// Arcade path. The game's manager holds the mode number (+0) and the data loaded for that mode (+8, /Game/GameMode/Arcade/ModeN/StageData).
// It only counts if both agree; otherwise, { path: null, reason }.
const PATHS = { 1: 'SF1', 2: 'SF2', 3: 'ZERO', 4: 'SF3', 5: 'SF4', 6: 'SFV' };
function objectName(o) {
  const i = o.add(0x18).readU32();
  return R(G.names).readPointer().add(8 * (i >>> 14)).readPointer().add(8 * (i & 16383)).readPointer().add(16).readUtf8String();
}
function arcadePath() {
  try {
    const manager = R(G.engine).readPointer().add(0x1e0).readPointer().add(0xc8).readPointer(), mode = manager.readS32();
    if (!PATHS[mode]) return { path: null, reason: 'mode ' + mode };
    const data = objectName(manager.add(8).readPointer().add(0x20).readPointer());
    if (data !== '/Game/GameMode/Arcade/Mode' + mode + '/StageData') return { path: null, reason: 'mode ' + mode + ' but data ' + data };
    return { path: PATHS[mode] };
  } catch (e) { return { path: null, reason: String(e) }; }
}
let draw = null, myDraw = null;               // last choice: the game sets up each fight twice (VS screen and fight)
// Your character. That packet is your saved settings: they are changed only while the game copies them to the fight and given back
// when the function returns. Custom colors (+0x18) belong to the costume you chose, so they are not applied to the drawn one.
function dressMe(p, fighterCode, before, state) {
  const list = CFG.costumeList[fighterCode], base = CFG.baseCostume[fighterCode];
  if (!list || !base) return null;
  if (!myDraw || myDraw.fighterCode !== fighterCode || myDraw.used || Date.now() - myDraw.when > 90000) {
    const t = list.length ? list[Math.floor(Math.random() * list.length)] : base;
    myDraw = { fighterCode, t, c: CFG.randomColor ? Math.floor(Math.random() * t[2]) : 0, used: false, when: Date.now() };
  }
  const { t, c } = myDraw, costume = p.add(0x10), color = p.add(0x14), customColors = p.add(0x20), n = customColors.readS32();
  costume.writeS32(t[0]); color.writeS32(c); customColors.writeS32(0);
  log({ ev: 'my_costume', fighterCode, chosen: before, to: [t[0], c], folder: t[1], state });
  return () => { costume.writeS32(before[0]); color.writeS32(before[1]); customColors.writeS32(n); };
}
function hookCostumes() {
  Interceptor.attach(R(F.packet), {
    onEnter(a) {
      try {
        settings = a[0].add(0x28).readPointer();
        const player = a[0].add(0x38).readS32(), state = whoSetsUp(this.context.rsp), arcade = /^Arcade/.test(state);
        setup = state;
        netState = /Online|Lounge|Tournament|Casual|Rank/.test(state); checkOnline();
        const fighterCode = readText(a[1]), costume = a[1].add(0x10), color = a[1].add(0x14);
        const before = [costume.readS32(), color.readS32()], mode = settings.readS32();
        if (!fighterCode) return;
        if (CFG.myCostumes && arcade && player === 0 && !isOnline) { this.giveBack = dressMe(a[1], fighterCode, before, state); return; }
        if (!CFG.costumes || !arcade || player !== 1 || isOnline) { log({ ev: 'setup', player: player + 1, fighterCode, state, costume: before }); return; }
        const { path, reason } = arcadePath();
        if (!path) { log({ ev: 'unknown_path', reason, fighterCode, state, costume: before }); return; }     // if we are not sure, the costume is left alone
        if (path !== 'SFV') { log({ ev: 'setup', player: 2, fighterCode, state, path, costume: before }); return; }
        const list = CFG.costumeList[fighterCode], base = CFG.baseCostume[fighterCode];     // only the ones turned on in the COSTUMES screen
        if (!list || !base) return;
        let t, c;
        if (draw && draw.fighterCode === fighterCode && Date.now() - draw.when < 90000) {
          t = draw.t; c = draw.to[1];
        } else {
          t = list.find(x => x[0] === before[0]);
          if (!t || Math.random() >= CFG.keepCostume) t = list.length ? list[Math.floor(Math.random() * list.length)] : base;
          c = CFG.randomColor ? Math.floor(Math.random() * t[2]) : 0;
          draw = { fighterCode, to: [t[0], c], t, when: Date.now() };
        }
        costume.writeS32(t[0]); color.writeS32(c);
        log({ ev: 'costume', fighterCode, from: before, to: [t[0], c], folder: t[1], state, path });
      } catch (e) { onceEvery('costumes', e); }
    },
    onLeave() { if (this.giveBack) this.giveBack(); }
  });
  Interceptor.attach(R(F.online), { onEnter(a) { try { const n = a[0].add(0x28).readPointer(); if (!n.isNull()) settings = n; } catch (e) { } } });
}

// ---------------------------------------------------------------- random stages (Arcade SFV path only)
// The game has already picked the stage and holds it in a local copy, right before loading it: only that copy is changed.
// The stored run (rivals, score, ending and what is sent when it finishes) is not touched.
let spot = null, lastStage = '';                 // spot: the one for the current fight (set up twice: intro and fight)
function changeStage(state, copy, session) {
  if (isOnline) return;
  const from = readText(copy), type = state.add(0x5e4).readS32();
  if (type === 4) { log({ ev: 'bonus_stage', from }); return; }      // the bonus stage needs its own
  const { path, reason } = arcadePath();
  if (!path) { log({ ev: 'unknown_path', reason, stage: from }); return; }
  if (path !== 'SFV') { log({ ev: 'stage', from, path, changed: false }); return; }
  if (!/^[A-Z0-9]{3}$/.test(from)) { log({ ev: 'unknown_stage', from, type }); lastStage = from; return; }
  const fight = session.add(0x88).readS32() + ':' + state.add(0x5e0).readS32();      // how many so far and which one it is
  if (!spot || spot.fight !== fight) {
    const others = CFG.stageList.filter(c => c !== lastStage), list = others.length ? others : CFG.stageList;
    if (!list.length) return;                     // none turned on: the game's own
    spot = { fight, to: list[Math.floor(Math.random() * list.length)] };
    lastStage = spot.to;
  }
  const letters = copy.readPointer();
  for (let i = 0; i < 3; i++) letters.add(2 * i).writeU16(spot.to.charCodeAt(i));
  log({ ev: 'stage', from, to: spot.to, type, fight, path, changed: true });
}
function hookStages() {
  Interceptor.attach(R(F.arcadeRun), { onEnter() { spot = null; } });               // another Arcade run starts
  Interceptor.attach(R(F.stage), function () {                                   // inside the function: r13 = state, r15 = run
    try { changeStage(this.context.r13, this.context.rbp.sub(0x20), this.context.r15); } catch (e) { onceEvery('stages', e); }
  });
}

// ---------------------------------------------------------------- search for game objects (read only)
const cm = new CModule(`
#include <gum/guminterceptor.h>
static int same_text(const char *a, const char *b) { while (*a && *a == *b) { a++; b++; } return *a == *b; }
static const char *name_of(void ***t, unsigned i) { void **c = t[i / 16384]; char *e = c ? (char *) c[i % 16384] : 0; return e && !(*(unsigned *) e & 1) ? e + 16 : ""; }
int search(char **o, int n, void ***t, const char *name, const char *kind, void **out, int max) {
  int k = 0; char *yes = 0, *no = 0;
  for (int i = 0; i < n && k < max; i++) {
    char *x = o[i]; if (!x) continue;
    char *c = *(char **) (x + 0x10); if (!c || c == no) continue;
    if (c != yes) { if (!same_text(name_of(t, *(unsigned *) (c + 0x18)), kind)) { no = c; continue; } yes = c; }
    if (name && !same_text(name_of(t, *(unsigned *) (x + 0x18)), name)) continue;
    out[k++] = x;
  }
  return k;
}`);
const _search = new NativeFunction(cm.search, 'int', ['pointer', 'int', 'pointer', 'pointer', 'pointer', 'pointer', 'int']);
const out = Memory.alloc(8 * 64);
function findObjects(name, kind) {
  const n = _search(R(G.objects).readPointer(), R(G.nObjects).readS32(), R(G.names).readPointer(),
    name ? Memory.allocUtf8String(name) : ptr(0), Memory.allocUtf8String(kind), out, 64);
  const r = [];
  for (let i = 0; i < n; i++) r.push(out.add(8 * i).readPointer());
  return r;
}

// ---------------------------------------------------------------- pad (LB / LT)
// The mod types nothing. LB and LT are hidden from the game and leave a request; when the game asks which move
// is next (selector), it is shown the complete command and only that move as a candidate. If the game does not
// allow it yet, nothing is sent: the request waits a few frames and comes out on the first possible one.
const BTN = { UP: 1, DOWN: 2, LEFT: 4, RIGHT: 8, BACK: 0x20, LB: 0x100, RB: 0x200, A: 0x1000, B: 0x2000, X: 0x4000, Y: 0x8000 };
const ATTACK = BTN.X | BTN.Y | BTN.RB | BTN.A | BTN.B;
const STICK = 16000, TRIG = 60;
const st = { L1: false, L2: false, S: false, xa: 0, hidden: 0, tLB: -99, tXA: -99, swallow: 0, stalled: false, cameOut: false, pend: null, lastMove: null, ready: false,
  fromLB: false, hold: 0 };                        // fromLB: the current move came from LB | hold: buttons that count as held while LB stays down

function direction(w, lx, ly) {
  const left = (w & BTN.LEFT) || lx < -STICK, right = (w & BTN.RIGHT) || lx > STICK;
  if ((w & BTN.DOWN) || ly < -STICK) return 'down';
  if (pad.facingRight ? right : left) return 'forward';
  if (pad.facingRight ? left : right) return 'back';
  return 'neutral';
}
let reading = 0;                                   // pad readings = frames
const XA = BTN.X | BTN.A;                          // with LB, either of the two asks for the EX version
const releasePad = () => Object.assign(st, { L1: false, L2: false, S: false, xa: 0, hidden: 0, tLB: -99, tXA: -99, swallow: 0, stalled: false, cameOut: false, pend: null, lastMove: null, fromLB: false, hold: 0 });
// Select is the taunt, except where the game uses it to restart (Training, trials) and in replays.
function selectNormal() {
  if (setup) return /^(Training|Trial|Tips|Replay)/.test(setup);
  try { return !settings || settings.readS32() === 2; } catch (e) { return true; }     // 2 = Training
}
function processPad(s) {
  const now = ++reading, V = CFG.window;
  let w = s.add(4).readU16();
  const lt = s.add(6).readU8(), lx = s.add(8).readS16(), ly = s.add(10).readS16();
  const L1 = !!(w & BTN.LB), L2 = lt > TRIG, new1 = L1 && !st.L1, new2 = L2 && !st.L2;
  st.L1 = L1; st.L2 = L2;
  if (!L1) st.hold = 0;                                              // LB released: the special's button too
  w &= ~BTN.LB; s.add(6).writeU8(0);                                   // LB and LT never reach the game
  let newS = false;
  if (!pad.obj || selectNormal()) st.S = !!(w & BTN.BACK);
  else { const S = !!(w & BTN.BACK); newS = S && !st.S; st.S = S; w &= ~BTN.BACK; }
  // X / A together with LB, in any order and within V frames: EX version. That press never reaches the game.
  const xa = w & XA, fresh = xa & ~st.xa;
  let ex = false;
  st.xa = xa;
  if (pad.obj) {
    if (new1) {
      st.tLB = now; st.cameOut = false; st.hidden |= xa;
      if (now - st.tXA <= V) { ex = true; st.swallow = now + 12; }   // X / A came first: it is erased from the game's history
    }
    if (fresh) {
      if (L1 || now - st.tLB <= V || (st.pend && st.pend.button === 'LB')) { ex = true; st.hidden |= fresh; }
      else st.tXA = now;
    }
    if (now - st.tXA > V) st.stalled = false;
    const dir = direction(w, lx, ly);
    if (new1 || new2) st.pend = { button: new1 ? 'LB' : 'LT', dir, t0: now, ex: new1 && ex };
    else if (ex && st.pend && st.pend.button === 'LB') st.pend.ex = true;
    else if (ex && L1 && !st.cameOut) st.pend = { button: 'LB', dir, t0: now, ex };
    else if (newS && !st.pend) st.pend = { button: 'Select', dir: 'neutral', t0: now };
  }
  st.hidden &= xa;                                                     // once released they are normal buttons again
  w &= ~st.hidden; s.add(4).writeU16(w);
  const p = st.pend;
  if (!p) return;
  if (now - p.t0 > CFG.wait) {                 // it could not come out in time: forgotten, nothing is sent
    st.pend = null;
    log({ ev: 'expired', button: p.button, dir: p.dir, ex: p.ex, air: pad.air });
    return;
  }
  // while there is a request, neither the direction nor other attacks count. Only exception: blocking if it cannot come out yet.
  const dir = direction(w & ~BTN.DOWN, lx, 0);
  s.add(7).writeU8(0);
  if (!st.ready && dir === 'back') { s.add(4).writeU16(w & ~ATTACK); return; }
  s.add(4).writeU16(w & ~(0xf | ATTACK)); s.add(8).writeS16(0); s.add(10).writeS16(0);
}

// --- the game's input history: 64 frames of 5 words {held, just pressed, released, released, side}
const N_HIST = 64, O_HIST = 0x10, O_OLDEST = 0x290, O_CURRENT = 0x294, O_CHARGES = 0x3a0;
const memo = new Map();
const word = h => h | (h & 0xf ? 0 : 0x1000) | (h & 0x3f0 ? 0 : 0x2000);
function writeHistory(c, steps, index, side) {
  const u = new Uint16Array(N_HIST * 5), spin = h => side === 1 ? (h & ~0xc) | (h & 4 ? 8 : 0) | (h & 8 ? 4 : 0) : h;
  for (let k = 0; k < N_HIST; k++) { u[5 * k] = 0x3000; u[5 * k + 4] = side; }
  let before = 0x3000;
  steps.forEach((q, j) => {
    const v = word(spin(q)), e = 5 * ((index - steps.length + 1 + j + 2 * N_HIST) % N_HIST);
    const changes = (v & 0x100f) !== (before & 0x100f);
    u[e] = v; u[e + 1] = (v & ~before & 0x2ff0) | (changes ? v & 0x100f : 0); u[e + 2] = u[e + 3] = before & ~v;
    before = v;
  });
  c.add(O_HIST).writeByteArray(u.buffer);
  c.add(O_OLDEST).writeS32((index + 1) % N_HIST);
}
// Presents move m to the original selector. Returns its answer and leaves the game's memory as it was.
function present(original, a, m, pos) {
  const c = a[0], list = a[2], nc = pad.bcm.charges.length;
  let h = memo.get(m.i);
  if (!h) memo.set(m.i, h = histories(pad.bcm, m));
  const index = c.add(O_CURRENT).readS32(), side = c.add(O_HIST + 10 * index + 8).readU16();
  const oldHistory = c.add(O_HIST).readByteArray(10 * N_HIST), oldOldest = c.add(O_OLDEST).readS32();
  const oldCharges = nc ? c.add(O_CHARGES).readByteArray(16 * nc) : null;
  const oldList = list.readByteArray(8), oldCount = list.add(0x400).readU64();
  try {
    if (pos) list.writeByteArray(list.add(8 * pos).readByteArray(8));
    list.add(0x400).writeU64(1);
    for (const k of h.charges) { const q = c.add(O_CHARGES + 16 * k); q.add(10).writeS16(0x7fff); q.add(14).writeS16(0); }
    for (const steps of h.list) {
      writeHistory(c, steps, index, side);
      const r = original(...a);
      if (r) return r;
    }
    return 0;
  } finally {
    list.writeByteArray(oldList); list.add(0x400).writeU64(oldCount);
    c.add(O_HIST).writeByteArray(oldHistory); c.add(O_OLDEST).writeS32(oldOldest);
    if (oldCharges) c.add(O_CHARGES).writeByteArray(oldCharges);
  }
}
function serve(original, a) {
  const c = a[0], p = st.pend, index = c.add(O_CURRENT).readS32();
  // the game sometimes asks again about the frame in which the move was chosen: it gets the same answer
  const u = !p && st.lastMove && st.lastMove.index === index && reading - st.lastMove.t < 40 ? st.lastMove : null;
  if (!p && !u) return 0;
  const n = Number(a[2].add(0x400).readU64()), pos = new Map();
  for (let k = 0; k < n && k < 128; k++) { const i = a[2].add(8 * k).readS16(); if (!pos.has(i)) pos.set(i, k); }
  let levels, followed = false;
  if (u) levels = [u.wanted];
  else if (p.button === 'LT') levels = pad.obj.LT[p.dir];
  else if (p.button === 'Select') levels = pad.obj.taunt;
  else {
    const from = t => t[p.dir] || t.neutral || [], o = pad.obj, media = from(pad.air ? o.LBair : o.LB), ex = from(pad.air ? o.EXair : o.EX);
    // LB again during a move with follow-ups: the one for that direction. If it is not offered yet, we wait; no other comes out instead.
    const g = o.CONT.find(q => q.all.some(i => pos.has(i))), which = t => (g && (t[p.dir] || t.neutral)) || [], next = g ? which(g.normal) : [], nextEX = g ? which(g.ex) : [];
    followed = next.length > 0 || (p.ex && nextEX.length > 0);         // with nothing in that direction, LB does the usual
    // LB alone: if the EX is available, V frames are allowed in case X / A arrives. With no meter or no EX there is no wait.
    if (!p.ex && reading - p.t0 < CFG.window && [...nextEX, ...ex].some(i => pos.has(i) && !media.includes(i) && !next.includes(i))) { st.ready = true; return 0; }
    const base = next.length ? next : media;
    levels = p.ex ? [nextEX, ex, base] : [base];
  }
  const sortMoves = l => l.filter(i => pos.has(i)).sort((x, y) => !!(pad.byId.get(x).btn & 0xf) - !!(pad.byId.get(y).btn & 0xf) || pos.get(x) - pos.get(y));
  const cand = levels.flatMap(sortMoves);
  if (p && a[4].toInt32() > 1) st.ready = cand.length > 0;
  for (const i of cand) {
    const r = present(original, a, pad.byId.get(i), pos.get(i));
    if (!r) continue;
    if (p) {
      st.lastMove = { index, t: reading, wanted: levels.find(l => l.includes(i)) };
      if (p.button === 'LB') st.cameOut = true;
      st.pend = null;
      const m = pad.byId.get(i);
      st.fromLB = p.button === 'LB'; st.hold = st.fromLB && st.L1 && pad.obj.HOLDABLE.has(i) ? buttonsOf(m) : 0;
      expectAction({ button: p.button, dir: p.dir, ex: p.ex, continuacion: followed || undefined, air: pad.air, wait: reading - p.t0 }, m);
    }
    return r;
  }
  if (cand.length && p) onceEvery('command', 'the game does not recognize ' + cand.map(i => pad.byId.get(i).name).join(' '));
  return 0;
}
// Manual inputs. It only steps in when X or A has just been pressed: if it is the only button, its attack waits up to V frames
// in case LB arrives (the game keeps the press with its direction). If LB arrives, that press is hidden from the game.
function byHand(original, a) {
  const V = CFG.window, tx = reading - st.tXA, clean = reading < st.swallow, c = a[0];
  if (!clean && !(tx < V) && !st.stalled) return original(...a);
  const actual = (c.add(O_OLDEST).readS32() + N_HIST - 1) % N_HIST, en = k => c.add(O_HIST + 10 * k);
  if (clean) {
    const before = c.add(O_HIST).readByteArray(10 * N_HIST);
    try {
      for (let k = 0; k <= tx && k < 20; k++) {
        const e = en((actual - k + N_HIST) % N_HIST);
        for (let j = 0; j < 8; j += 2) e.add(j).writeU16(e.add(j).readU16() & ~(LP | LK));
        if (!(e.readU16() & 0x3f0)) e.writeU16(e.readU16() | 0x2000);
      }
      return original(...a);
    } finally { c.add(O_HIST).writeByteArray(before); }
  }
  if (tx < V) {
    const before = a[1].readByteArray(24), r = original(...a);
    if (!r) return r;
    const m = pad.byId.get(a[1].readS32()), k = a[1].add(8).readS32();
    if (!m || !(m.btn & (LP | LK))) return r;                          // not an X / A attack
    let age = 0, pressed = 0;
    const isNew = e => en((actual - e + N_HIST) % N_HIST).add(2).readU16() & (LP | LK);
    while (age <= tx && !isNew(age)) age++;
    if (age > tx) return r;                                           // that press has not reached the game yet
    if (k >= 0 && k < N_HIST && (actual - k + N_HIST) % N_HIST > tx) return r;   // it comes from an earlier press
    for (let e = 0; e <= age; e++) pressed |= en((actual - e + N_HIST) % N_HIST).readU16() & 0x3f0;
    if (pressed !== LP && pressed !== LK) return r;                          // with another button (throw, manual EX...) there is no wait
    a[1].writeByteArray(before); st.stalled = true;
    return 0;
  }
  // the attack that was waiting: the game's window is widened just enough to find it
  if (a[4].toInt32() <= V && c.add(O_CURRENT).readS32() === actual) a = [...a.slice(0, 4), ptr(V + 1), ...a.slice(5)];
  return original(...a);
}
// After an LB, what the game would do with the direction alone (Braking, Drop Back) is removed from the list: it only comes out with another LB.
function withoutAuto(a, f) {
  const S = pad.obj.AUTO;
  if (!st.fromLB || !S.size) return f();
  const l = a[2], n = Math.min(128, Number(l.add(0x400).readU64())), remaining = [];
  for (let k = 0; k < n; k++) if (!S.has(l.add(8 * k).readS16())) remaining.push(k);
  if (remaining.length === n) return f();
  const before = l.readByteArray(0x408);
  try {
    remaining.forEach((k, j) => { if (k !== j) l.add(8 * j).writeByteArray(l.add(8 * k).readByteArray(8)); });
    l.add(0x400).writeU64(remaining.length);
    return f();
  } finally { l.writeByteArray(before); }
}
let _selector = null;                              // live reference: if it were released, the game would crash
function hookSelector() {
  const types = ['pointer', 'pointer', 'pointer', 'pointer', 'pointer', 'pointer', 'pointer', 'pointer'];
  const original = new NativeFunction(R(F.selector), 'int', types);
  _selector = new NativeCallback((...a) => {
    if (isOnline || !pad.obj || !L[0] || !L[0].cmd || !a[0].equals(L[0].cmd)) return original(...a);
    try {
      const r = st.pend || st.lastMove ? serve(original, a) : 0;
      if (r) return r;
      const q = withoutAuto(a, () => byHand(original, a));
      if (q) { st.fromLB = false; st.hold = 0; }         // something else was started by hand
      return q;
    } catch (e) { releasePad(); onceEvery('selector', e); }
    return original(...a);
  }, 'int', types);
  Interceptor.replace(R(F.selector), _selector);
}
// Hold LB. The script of a move with a held version asks "is its button still down?" and a no leads to the normal one.
// While LB stays down the answer is yes, only to that question: nothing is pressed, so no other attack can come out.
let _held = null, _released = null;
function hookHold() {
  const mine = c => st.hold && !isOnline && L[0] && L[0].cmd && c.equals(L[0].cmd);
  const t1 = ['pointer', 'int', 'int', 'int'], o1 = new NativeFunction(R(F.held), 'int', t1);
  _held = new NativeCallback((c, buttons, side, all) => {
    const r = o1(c, buttons, side, all);
    if (r || !mine(c) || buttons & 0xf) return r;
    return (all ? !(buttons & ~st.hold) && !!buttons : !!(buttons & st.hold)) ? 1 : 0;
  }, 'int', t1);
  const t2 = ['pointer', 'pointer', 'int'], o2 = new NativeFunction(R(F.released), 'int', t2);
  _released = new NativeCallback((c, x, buttons) => {
    const r = o2(c, x, buttons);
    return r && mine(c) && buttons && !(buttons & ~st.hold) ? 0 : r;
  }, 'int', t2);
  Interceptor.replace(R(F.held), _held);
  Interceptor.replace(R(F.released), _released);
}
function hookPad() {
  const m = Process.findModuleByName('XINPUT1_3.dll');
  if (!m) { log({ ev: 'error', where: 'pad', e: 'no XINPUT1_3.dll' }); return; }
  let packet = 0x40000000;
  Interceptor.attach(m.getExportByName('XInputGetState'), {
    onEnter(a) { this.i = a[0].toInt32(); this.s = a[1]; },
    onLeave(r) {
      if (this.i !== 0) return;
      try {
        if (globalThis.TEST_PAD && globalThis.TEST_PAD(this.s)) r.replace(ptr(0));
        else if (r.toInt32() !== 0) return;
        if (!CFG.controls || isOnline || !inFight()) { releasePad(); return; }
        processPad(this.s);
        this.s.writeU32(++packet >>> 0);
      } catch (e) { onceEvery('pad', e); }
    }
  });
}

// ---------------------------------------------------------------- start
const problem = checkVersion();
if (problem) log({ ev: 'aborted', reason: 'different game version (' + problem + '): the mod touches nothing' });
else {
  hookCostumes(); hookFight(); hookPad();
  if (CFG.controls) { hookSelector(); hookHold(); }
  if (CFG.stages && CFG.stageList.length) hookStages();
  log({ ev: 'active', controls: CFG.controls, charge: CFG.charge, costumes: CFG.costumes, me: CFG.myCostumes, stages: CFG.stages ? CFG.stageList.length : 0 });
}
rpc.exports = { quit() { restoreCharges(); st.pend = st.lastMove = null; st.hold = 0; if (_selector) { Interceptor.revert(R(F.selector)); Interceptor.revert(R(F.held)); Interceptor.revert(R(F.released)); Interceptor.flush(); } return true; }, state() { return { L: L.map(l => l && { x: l.x, y: l.y, health: l.health, max: l.max, ca: l.ca, caMax: l.caMax, action: l.action }), isOnline, mode: settings && settings.readS32() }; } };
