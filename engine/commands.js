// Reads a character's command table (BCM) and decides which special goes to each direction of LB / LT.
// Pure functions: they take the bytes of the table. Used by the mod inside the game and by the HTML table generator.
'use strict';

const DIR_UP = 1, DIR_DOWN = 2, DIR_BACK = 4, DIR_FORWARD = 8;                          // BCM direction bits
const LP = 0x10, MP = 0x20, HP = 0x40, LK = 0x80, MK = 0x100, HK = 0x200;      // BCM button bits
const PUNCHES = 0x70, KICKS = 0x380;
const VARIANT = 2;                    // each order has 4 variants; the 3rd is the normal pad control

function readBCM(ab) {
  const d = new DataView(ab), u16 = o => d.getUint16(o, true), u32 = o => d.getUint32(o, true);
  if (u32(0) !== 0x4d434223) throw new Error('not a BCM');                  // "#BCM"
  const nc = u16(0xc), ni = u16(0xe), nm = u16(0x10);
  const oc = u32(0x14), oi = u32(0x18), om = u32(0x1c), on = u32(0x20);
  const charges = [], orders = [], moves = [];
  for (let i = 0; i < nc; i++) {
    const p = u32(oc + 4 * i);
    charges.push({ off: p, dir: u16(p), frames: u16(p + 8) });
  }
  for (let i = 0; i < ni; i++) {
    const p = u32(oi + 4 * i), parts = [];
    if (p) {
      const e = u32(p + 4 * VARIANT) || [0, 1, 3].map(k => u32(p + 4 * k)).find(x => x);
      const n = e ? Math.min(u32(p + e), 16) : 0;
      for (let j = 0; j < n; j++) {
        const q = p + e + 4 + 16 * j;
        parts.push({ type: u16(q), value: u16(q + 4), times: u16(q + 12) });
      }
    }
    orders.push(parts);
  }
  for (let i = 0; i < nm; i++) {
    const p = u32(om + 4 * i);
    if (!p) continue;
    let q = u32(on + 4 * i), name = '';
    for (let c; (c = d.getUint8(q)); q++) name += String.fromCharCode(c);
    // +4: in which jumps it is valid (one bit per type of jump; 0 = not aerial)
    moves.push({ i, name, btn: u16(p), flags: u16(p + 2), air: (u32(p + 4) & 7) !== 0, vt: u16(p + 0x16), cat: u16(p + 0x18), cost: u16(p + 0x22),
                order: d.getInt16(p + 0x30, true), action: u16(p + 0x32), style: u16(p + 0x1c), vs: d.getUint8(p + 0x36), state: u16(p + 0x54) });
  }
  // state lists: which moves the game offers in each situation (0 = standing). What is not in list 0 does not come out by itself.
  const nk = u16(0x12), ok = u32(0x24), byId = new Map(moves.map(m => [m.i, m]));
  for (const m of moves) m.lists = [];
  for (let k = 0; ok && k < nk; k++) {
    const p = u32(ok + 4 * k), n = p ? u32(p + 4) : 0, o = p ? u32(p + 12) : 0;
    for (let j = 0; o && j < n; j++) { const m = byId.get(d.getInt16(p + o + 2 * j, true)); if (m) m.lists.push(k); }
  }
  return { charges, orders, moves };
}

const lowest = m => m & -m;
const dirOf = p => (p.value & 0xf);

// Buttons that must be pressed for this move.
function buttonsOf(m) {
  const b = m.btn & 0x3f0, kind = m.flags & 0xf0;
  if (kind === 0x20) return b;                                 // every one in the mask
  if (kind === 0x30) { const a = lowest(b); return a | lowest(b & ~a); }   // any two (EX)
  return lowest(b);
}
const onRelease = m => (m.flags & 0xf000) === 0x4000;            // comes out when the button is RELEASED (Bullhorn, Zonk Knuckle...)

function kindOf(bcm, m) {
  const parts = m.order >= 0 ? bcm.orders[m.order] : [];
  if (m.cat & 0x4000) return 'projectile';
  if (parts.some(p => p.type === 2)) return 'spin';
  const dirs = parts.filter(p => p.type === 0).map(dirOf);
  const c = parts.filter(p => p.type === 1).map(p => (bcm.charges[p.value] || {}).dir || 0)[0] || 0;
  const last = dirs[dirs.length - 1] || 0;
  if (c & 0xf) {
    if ((c & DIR_DOWN) && (last & DIR_UP)) return 'antiair';
    if ((c & DIR_BACK) && (last & DIR_FORWARD)) return 'advance';
    return 'other';
  }
  if (dirs.length && (dirs[0] & DIR_FORWARD) && dirs.includes(DIR_DOWN) && (last & DIR_FORWARD)) return 'antiair';
  if ((last & DIR_FORWARD) && dirs.some(d => d & DIR_DOWN)) return 'advance';
  if ((last & DIR_BACK) && dirs.some(d => d & DIR_DOWN)) return 'back';
  return 'other';
}

function signature(bcm, m) {
  if (m.order < 0) return 'noInput' + (m.btn & 0x3f0);
  return bcm.orders[m.order].map(p => p.type === 0 ? 'd' + dirOf(p) : p.type === 1 ? 'c' + ((bcm.charges[p.value] || {}).dir || 0)
    : p.type === 2 ? 'g' + p.value : 'm' + p.value).join('.');
}

// Base name: the versions (_L/_M/_H/_EX, T_, VS2_...) count as a single move.
function rootName(n) {
  const a = n.toUpperCase().replace(/^(T_|R_|GND_|AIR_|FAIR_|VS\d?_|WJ_)+/, '').replace(/[-_ ]?(LP|MP|HP|LK|MK|HK|L|M|H|EX|S)([-_ ]?LV ?\d)?(_\d)?$/, '');
  const b = a.replace(/[-_ ]\d+$/, '');
  return b.length > 3 ? b : a;
}

function specials(bcm) {
  const g = new Map();
  // versions tied to V-Skill II (VS2_...) go last: they only count if there is no normal one
  const moves = bcm.moves.filter(m => !/^VS/i.test(m.name)).concat(bcm.moves.filter(m => /^VS/i.test(m.name)));
  for (const m of moves) {
    if (!(m.cat & 0xc) || (m.cat & 0x10) || !(m.btn & 0x3f0)) continue;
    if (m.vt || m.state >= 2 || /^(CPU|VT|AI(?!R)|TC_|AB_|CHECK)|[_ -](AI|CPU)$|(^|[_ ])VT\d?([_ -]|$)|CANCEL|LOOP/i.test(m.name)) continue;
    const limb = m.btn & PUNCHES ? 'P' : 'K', k = signature(bcm, m) + limb + (m.air ? 'A' : '');
    if (!g.has(k)) g.set(k, { limb, air: m.air, noInput: m.order < 0, mash: m.order >= 0 && bcm.orders[m.order].some(p => p.type === 3),
                              name: m.name, kind: kindOf(bcm, m), i: m.i, strengths: {} });
    const f = g.get(k).strengths, b = m.btn & 0x3f0;
    const which = m.cat & 8 ? 'EX' : m.cat & 0x100 ? 'L' : m.cat & 0x200 ? 'M' : m.cat & 0x400 ? 'H'
      : (b === LP || b === LK) ? 'L' : (b === MP || b === MK) ? 'M' : (b === HP || b === HK) ? 'H' : 'M';
    if (!f[which]) f[which] = m;
  }
  return [...g.values()];
}

// Default layout (SF6 modern style):
//   LB = projectile or spin | → = anti-air | ↓ = advance or attack | ← = backward or defensive
const HOME_SLOT = { projectile: 'neutral', spin: 'neutral', antiair: 'forward', advance: 'down', back: 'back' };
const FALLBACK_SLOTS = { projectile: ['down', 'back', 'forward', 'neutral'], spin: ['back', 'down', 'forward', 'neutral'],
  antiair: ['down', 'back', 'neutral', 'forward'], advance: ['down', 'forward', 'back', 'neutral'],
  back: ['back', 'down', 'neutral', 'forward'], other: ['back', 'down', 'neutral', 'forward'] };

function distribute(list) {
  const slots = {}, taken = new Set(), roots = new Set();
  const order = list.slice().sort((a, b) => (a.mash - b.mash) || (a.noInput - b.noInput) || ((a.limb !== 'P') - (b.limb !== 'P')) || (a.i - b.i));
  const take = (s, g) => { slots[s] = g; taken.add(g); roots.add(rootName(g.name)); };
  const isFree = g => !taken.has(g) && !roots.has(rootName(g.name));
  for (const c of ['projectile', 'spin', 'antiair', 'advance', 'back']) {
    const g = order.find(x => x.kind === c && isFree(x) && !x.noInput && !x.mash);
    if (g && !slots[HOME_SLOT[c]]) take(HOME_SLOT[c], g);
  }
  while (Object.keys(slots).length < 4) {
    const repeated = new Set([...taken].map(g => g.kind));
    const cand = order.filter(isFree);
    if (!cand.length) break;
    const score = g => g.mash * 8 + g.noInput * 4 + repeated.has(g.kind) * 2 + (g.kind === 'projectile');
    cand.sort((a, b) => score(a) - score(b));
    const gap = FALLBACK_SLOTS[cand[0].kind].find(s => !slots[s]);
    if (!gap) break;
    take(gap, cand[0]);
  }
  // LB alone always does something: if the character does not have four specials, it repeats the advancing one or whatever there is
  if (!slots.neutral) { const g = slots.down || slots.forward || slots.back; if (g) slots.neutral = g; }
  return slots;
}

// ---- written assignments (assignments.js). The character is recognized by its own table: it is the only one with all those names.
const SLOTS = [['LB', 'neutral'], ['LB', 'forward'], ['LB', 'down'], ['LB', 'back'], ['LBair', 'neutral'], ['LBair', 'forward'], ['LBair', 'down'], ['LBair', 'back']];
const readAssignments = t => t.split(';').map((c, k) => ({ group: SLOTS[k][0], dir: SLOTS[k][1],
  moves: c.split('+').filter(x => x).map(x => { const [name, official, command] = x.split('='); return { name, official, command }; }) })).filter(c => c.moves.length);
function whoIs(bcm) {
  const available = new Set(bcm.moves.map(m => m.name));
  const son = Object.keys(ASSIGNMENTS).filter(c => readAssignments(ASSIGNMENTS[c]).every(s => s.moves.every(m => available.has(m.name))));
  return son.length === 1 ? son[0] : null;
}
function fromAssignments(bcm, code) {
  const plan = { LB: {}, LBair: {} };
  for (const c of readAssignments(ASSIGNMENTS[code])) {
    const gs = c.moves.map(x => {
      const m = bcm.moves.find(y => y.name === x.name), k = signature(bcm, m);
      // its EX: same command and offered in the same situation (standing, or in the same jump)
      const possible = bcm.moves.filter(y => (y.cat & 8) && !(y.cat & 0x10) && !y.vt && y.state < 2 && (y.style & m.style || y.style === m.style) && !!(y.btn & PUNCHES) === !!(m.btn & PUNCHES) && (y.btn & 0x3f0) && signature(bcm, y) === k
        && !/^VS|CANCEL/i.test(y.name) && !NOT_PLAYER.test(y.name) && (c.group === 'LBair' ? !y.lists.includes(0) && y.lists.some(l => m.lists.includes(l)) : y.lists.includes(0)));
      // better the one with the same name; if none, one that is not another move's EX
      const EX = possible.find(y => core(y.name) === core(m.name)) || possible.find(y => !bcm.moves.some(z => !(z.cat & 8) && (z.cat & 4) && z.lists.includes(0) && core(z.name) === core(y.name)));
      return { limb: m.btn & PUNCHES ? 'P' : 'K', air: c.group === 'LBair', noInput: m.order < 0, name: m.name, official: x.official, command: x.command,
               kind: kindOf(bcm, m), i: m.i, strengths: EX ? { M: m, EX } : { M: m } };
    });
    plan[c.group][c.dir] = Object.assign(gs[0], { more: gs.slice(1) });
  }
  return plan;
}

function makePlan(bcm) {
  const ca = bcm.moves.filter(m => (m.cat & 0x10) && (m.btn & 0x3f0) && !/^(CPU|AI(?!R))|CANCEL/i.test(m.name));
  const best = l => l.find(m => !m.vt && m.state < 2) || l[0] || null, code = whoIs(bcm);
  const { LB, LBair } = code ? fromAssignments(bcm, code) : autoAssignments(bcm);
  return { code, LB, LBair, CA: best(ca.filter(m => !m.air)), CAair: best(ca.filter(m => m.air)),
           VR: bcm.moves.find(m => (m.cat & 0x40) && (m.btn & 0x3f0)) || null };
}
// Only for a character missing from assignments.js (or if the game changes the names): decided by the type of command.
function autoAssignments(bcm) {
  const all = specials(bcm), withCommand = all.filter(g => !g.noInput && !g.air).length;
  // Moves with no direction are usually follow-ups; they only count for characters with almost no others (Ed, Falke).
  // LB never spends meter: what only exists as an EX version is left out if there is something else.
  const withoutEX = l => { const n = l.filter(g => Object.keys(g.strengths).some(f => f !== 'EX')); return n.length ? n : l; };
  const ground = withoutEX(all.filter(g => !g.air && (!g.noInput || withCommand < 3))), air = withoutEX(all.filter(g => g.air && !g.noInput));
  return { LB: distribute(ground), LBair: distribute(air) };
}

// Move -> histories that the game recognizes, from shortest to longest.
// Each history is a list of frames (direction | buttons); the last one is "now". Nothing is typed: it is shown
// complete to the game's recognizer, so no crouch, step or jump is seen before the move.
function histories(bcm, m) {
  const buttons = buttonsOf(m), parts = m.order >= 0 ? bcm.orders[m.order] : [], charges = [], pre = [];
  let hold = 0, mashed = false;
  const append = h => { if (pre.length && pre[pre.length - 1] === h) pre.push(hold); pre.push(h); };   // the same thing twice: release in between
  for (const p of parts) {
    if (p.type === 1) {
      const c = bcm.charges[p.value];
      if (!c) continue;
      charges.push(p.value);
      const b = c.dir & 0x3f0;
      if (b) {
        const common = b & m.btn;
        hold = common ? lowest(common) : lowest(b);
        if (common && (m.flags & 0xf0) === 0x30) hold |= lowest(common & ~hold);
      }
      append((c.dir & 0xf) | hold);
    } else if (p.type === 0) {
      let d = p.value & 0xf;
      if ((d & 0xc) === 0xc) d &= ~DIR_BACK;                       // "forward or back": forward
      append(d | hold);
    } else if (p.type === 2) {                                  // spin: four different directions per turn
      for (let v = 0; v < Math.max(1, p.value); v++) for (const d of [DIR_FORWARD, DIR_DOWN, DIR_BACK, DIR_UP]) append(d);
    } else if (p.type === 3) {                                  // mash: press and release; the last press is the current one
      const b = p.value & 0x3f0;
      if (!b) { append(p.value & 0xf); continue; }
      const which = (b & buttons) || lowest(b);
      for (let i = 0; i < Math.max(1, p.times); i++) { if (pre.length && pre[pre.length - 1] & 0x3f0) pre.push(0); pre.push(which); }
      mashed = (which & buttons) !== 0;
    }
  }
  // 0x1000 = valid with no direction; "forward or back": forward
  const own = m.btn & 0x1000 ? 0 : (m.btn & 0xc) === 0xc ? m.btn & 0xb : m.btn & 0xf;
  const dir = (pre.length ? pre[pre.length - 1] & 0xf : 0) || own;
  const list = [];
  if (onRelease(m)) {                                            // comes out on release: the button was down and now it is not
    const s = hold || buttons;
    list.push([...pre.slice(0, -1), dir | s, dir], [...pre, dir | s, 0]);
  } else if (mashed) list.push(pre, [...pre, 0, buttons]);
  else list.push([...pre.slice(0, -1), dir | buttons], [...pre, dir | buttons], [...pre, buttons]);
  return { list, charges };
}

// Every form of the same move: with V-Trigger, after the V-Skill or when cancelling, the game uses another table entry.
const NOT_PLAYER = /^(CPU|AI(?!R)|CHECK)|[_ -](AI|CPU)$/i;
const core = n => rootName(n.replace(/^(CANCEL_|HORN_|VT\d?HP_|VT_?\d*_?|VS_?\d?_?|\d[LMH][PK]_)+/i, '').replace(/([_ ]?(TC_CANCEL|CANCELBAN|CANCEL|CHG|PC|C))+$/i, ''));
const strengthOf = m => {
  const b = m.btn & 0x3f0;
  return m.cat & 8 ? 'EX' : m.cat & 0x100 ? 'L' : m.cat & 0x200 ? 'M' : m.cat & 0x400 ? 'H'
    : (b === LP || b === LK) ? 'L' : (b === MP || b === MK) ? 'M' : (b === HP || b === HK) ? 'H' : 'M';
};
function family(bcm, g, strength) {
  const m = (strength === 'EX' && g.strengths.EX) || pickStrength(g, 'M'), isVButton = x => (x.flags & 0xf0) === 0x20 && [MP | MK, HP | HK].includes(x.btn & 0x3f0), f = strength || strengthOf(m), n = core(m.name), k = signature(bcm, m);
  const limb = x => x.btn & PUNCHES ? 'P' : 'K';
  // many aerials do not carry the aerial mark (Zanku, Yoga Gale...): then the same name outside the standing list counts
  const loose = g.air && !m.air, key = m.name.split(/[-_ ]/).sort((a, b) => b.length - a.length)[0];
  const same = x => loose ? !x.lists.includes(0) && x.name.includes(key) : x.air === m.air;
  return bcm.moves.filter(x => (x === m && strengthOf(m) === f) || ((x.cat & 0xc) && !(x.cat & 0x10) && (x.btn & 0x3f0) && same(x) && !isVButton(x) && !NOT_PLAYER.test(x.name)
    && limb(x) === limb(m) && strengthOf(x) === f && (core(x.name) === n || ((x.vt || x.state || x.air || loose) && x.order >= 0 && signature(bcm, x) === k)))).map(x => x.i);
}
// Follow-ups from assignments.js, with move numbers: [{ origin, dirs: { neutral: [{ official, ids }]... }, removes }]
const DIRS = ['neutral', 'forward', 'down', 'back'];
function followUps(bcm, code) {
  const num = new Map(bcm.moves.map(m => [m.name, m.i]));
  return (FOLLOW_UPS[code] || []).map(t => {
    const [origin, ...c] = t.split(';'), parse = x => (x || '').split('+').filter(y => y).map(y => { const [official, l] = y.split('='); return { official, ids: l.split(',').map(n => num.get(n.replace('!', ''))).filter(i => i !== undefined), onlyEX: l.split(',').filter(n => n[0] === '!').map(n => num.get(n.slice(1))) }; });
    return { origin, dirs: Object.fromEntries(DIRS.map((d, k) => [d, parse(c[k])]).filter(([, l]) => l.length)), removes: parse(c[4]).flatMap(x => x.ids) };
  });
}
const heldMoves = code => (HOLD[code] || '').split(';').filter(x => x).map(x => { const [name, official] = x.split('='); return { name, official }; });
// What can come out with each button. They are move numbers, by levels of preference; within a level, the rule is the
// order of the list the game gives on each frame (which already drops what cannot be done or paid for).
function targets(bcm, plan) {
  const from = f => bcm.moves.filter(m => (m.btn & 0x3f0) && !NOT_PLAYER.test(m.name) && f(m)).sort((a, b) => !!(a.btn & 0xf) - !!(b.btn & 0xf)).map(m => m.i);
  const g = t => Object.fromEntries(Object.entries(t).map(([k, x]) => [k, [...new Set([x, ...(x.more || [])].flatMap(y => family(bcm, y)))]]));
  const b = m => m.btn & 0x3f0, all = m => (m.flags & 0xf0) === 0x20;
  // some EX moves lack the "aerial" mark or have another order: then they are found by exact name
  const byName = x => { const n = pickStrength(x, 'M').name + '_EX'; return bcm.moves.filter(m => (m.cat & 8) && (m.btn & 0x3f0) && (m.name === n || m.name === n + '_C')); };
  const exOf = x => {
    const l = byName(x), f = family(bcm, l.length ? { strengths: { ...x.strengths, EX: l[0] } } : x, 'EX');
    return [...new Set([...l.map(m => m.i), ...f])];
  };
  const ex = t => Object.fromEntries(Object.entries(t).map(([k, x]) => [k, [...new Set([x, ...(x.more || [])].flatMap(exOf))]]));
  // follow-ups (known because the game never offers them standing): the ones that spend meter (or need two buttons because they are EX) are kept apart, only with LB + X / A
  const groups = followUps(bcm, plan.code), onlyEX = new Set(groups.flatMap(q => Object.values(q.dirs).flat().flatMap(x => x.onlyEX)));
  const byId = new Map(bcm.moves.map(m => [m.i, m])), costsMeter = i => { const m = byId.get(i); return onlyEX.has(i) || m.cost > 0 && m.cost < 0x8000 || !!(m.cat & 8) && (m.flags & 0xf0) === 0x30; };
  const part = (q, f) => Object.fromEntries(Object.entries(q.dirs).map(([d, l]) => [d, l.flatMap(x => x.ids).filter(f)]).filter(([, l]) => l.length));
  const CONT = groups.map(q => ({ all: Object.values(q.dirs).flat().flatMap(x => x.ids).filter(i => !byId.get(i).lists.includes(0)), normal: part(q, i => !costsMeter(i)), ex: part(q, costsMeter) }));
  // they come out by themselves with the direction, no button: after an LB they only count if LB is pressed again
  const AUTO = new Set(groups.flatMap(q => [...Object.values(q.dirs).flat().flatMap(x => x.ids), ...q.removes]).filter(i => !(byId.get(i).btn & 0x3f0)));
  const HOLDABLE = new Set(heldMoves(plan.code).flatMap(x => Object.values(plan.LB).flatMap(y => [y, ...(y.more || [])]).filter(y => y.name === x.name).flatMap(y => family(bcm, y))).filter(i => !(byId.get(i).cat & 8)));
  return { LB: g(plan.LB), LBair: g(plan.LBair), EX: ex(plan.LB), EXair: ex(plan.LBair), CONT, AUTO, HOLDABLE,
    taunt: [from(m => (m.cat & 0x8000) && !(m.btn & 0xf) && b(m) === (PUNCHES | KICKS))], LT: {
    neutral: [from(m => (m.cat & 0x10) && b(m) !== (PUNCHES | KICKS)), from(m => (m.cat & 0x10) && b(m) === (PUNCHES | KICKS))],   // Dan's Super Taunt, only if there is no other
    forward: [from(m => (m.cat & 0x20) || (b(m) === (MP | MK) && all(m)))],
    down: [from(m => (m.cat & 0x80) || (b(m) === (HP | HK) && all(m)))],
    // while blocking, the game only offers V-Reversal; on wake-up it offers both and V-Shift goes first
    back: [from(m => /^V_SH/i.test(m.name) && b(m) === (HP | MK)), from(m => m.cat & 0x40)] } };
}

function pickStrength(g, f) {
  const order = { L: ['L', 'M', 'H', 'EX'], M: ['M', 'L', 'H', 'EX'], H: ['H', 'M', 'L', 'EX'], EX: ['EX', 'H', 'M', 'L'] }[f];
  for (const k of order) if (g.strengths[k]) return g.strengths[k];
  return null;
}

// Official name of every move number the mod can launch (for the log and the check).
function officialNames(bcm, plan, obj) {
  const r = new Map(), put = (l, n) => { for (const i of l) if (!r.has(i)) r.set(i, n); }, uno = g => ({ LB: { x: { ...g, more: [] } }, LBair: {} });
  for (const q of followUps(bcm, plan.code)) for (const x of Object.values(q.dirs).flat()) put(x.ids, x.official);
  for (const t of ['LB', 'LBair']) for (const g of Object.values(plan[t])) for (const y of [g, ...(g.more || [])]) {
    const o = targets(bcm, uno(y)), n = y.official || y.name;
    put(o.LB.x, n); put(o.EX.x, 'EX ' + n);
  }
  const [ca, vs1, vs2, vt1, vt2, vr] = (LT_NAMES[plan.code] || '').split(';'), byId = new Map(bcm.moves.map(m => [m.i, m]));
  for (const i of obj.LT.neutral.flat()) put([i], byId.get(i).order >= 0 && bcm.orders[byId.get(i).order].some(p => p.type === 3) ? 'Raging Demon' : (byId.get(i).btn & 0x3f0) === 0x3f0 ? 'Super Taunt' : ca);
  for (const i of obj.LT.forward.flat()) put([i], byId.get(i).vs === 0x81 ? vs2 : vs1);
  for (const i of obj.LT.down.flat()) put([i], byId.get(i).vt === 0x8001 ? vt2 : byId.get(i).vt === 0x8000 ? vt1 : 'V-Trigger');
  put(obj.LT.back[0], 'V-Shift'); put(obj.LT.back[1], vr); put(obj.taunt.flat(), 'Taunt');
  return r;
}

// Readable summary for the HTML table.
function summary(ab) {
  const b = readBCM(ab), p = makePlan(b), o = targets(b, p), byId = new Map(b.moves.map(m => [m.i, m]));
  // the EX counts if the game offers it in the same situation as the normal one (standing, or in the same jump); otherwise it is a follow-up
  // the command as stored by the game, to check the official name
  const NUM = { 8: '6', 4: '4', 2: '2', 1: '8', 10: '3', 6: '1', 9: '9', 5: '7' };
  const motion = m => m.order < 0 ? '' : b.orders[m.order].map(p => p.type === 0 ? NUM[p.value & 15] || '' : p.type === 1 ? '[' + (NUM[(b.charges[p.value] || {}).dir & 15] || '') + ']' : p.type === 2 ? '360' : 'mash').join('').replace(/(mash)+/, 'mash');
  const kind = m => motion(m) + ' ' + (m.btn & 0x3f0).toString(16) + ' ' + (m.flags & 0xf0) + ' ' + (m.btn & 15);
  // doubtful: the game offers another move with the same command at the same time, so the command is not enough to tell them apart
  const withoutLevel = n => core(n).replace(/[-_ ]?LV ?\d/i, '');
  const doubtful = m => !m.vs && b.moves.some(x => x.action !== m.action && !x.vt && x.state < 2 && !(x.cat & 0x18) && !x.vs && x.lists.includes(0) === m.lists.includes(0) && x.lists.some(k => m.lists.includes(k) && k < 10)
    && (!x.style || !m.style || x.style & m.style) && x.state === m.state && !NOT_PLAYER.test(x.name) && x.cat & 4 && kind(x) === kind(m) && withoutLevel(x.name) !== withoutLevel(m.name));
  const comesOut = (x, e) => e.some(i => byId.get(i).lists.some(k => x.air ? k && x.strengths.M && x.strengths.M.lists.includes(k) : k === 0));
  const f = (s, ex) => Object.fromEntries(Object.entries(s).map(([k, g]) => [k, { ex: comesOut(g, ex[k]), name: g.name, moves: [g, ...(g.more || [])].map(y => ({ name: y.name, official: y.official, command: y.command, motion: motion(byId.get(y.i)), btn: byId.get(y.i).btn, flags: byId.get(y.i).flags, doubtful: doubtful(byId.get(y.i)) })), kind: g.kind, strengths: Object.keys(g.strengths), limb: g.limb }]));
  const costsMeter = i => o.CONT.some(q => Object.values(q.ex).flat().includes(i));
  const cont = followUps(b, p.code).map(q => ({ origin: q.origin, dirs: Object.fromEntries(Object.entries(q.dirs).map(([d, l]) => [d, l.map(x => ({ n: x.official, ex: x.ids.every(costsMeter) }))])) }));
  const move = m => m && { name: m.name, steps: histories(b, m).list[0] };
  return { code: p.code, LT: LT_NAMES[p.code], cont, holdable: heldMoves(p.code).map(x => x.official), LB: f(p.LB, o.EX), LBair: f(p.LBair, o.EXair), CA: move(p.CA), CAair: move(p.CAair), VR: move(p.VR), charges: b.charges.map(c => [c.dir, c.frames]) };
}
