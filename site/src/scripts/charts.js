/*
  The live gallery (components/Charts.astro): what the app's pages show, on a
  history invented from a fixed seed, so it is the same on every load and is
  nobody's. The history follows the app's own demo (src/NandWatch.Cli/
  DemoCommand.cs); names, order, words and rules follow its pages
  (src/NandWatch.App/Views and Charting, src/NandWatch.Core/Query and View), so
  a change there changes them here.
*/
import { lucide } from '../lib/icons.js';

const $ = (id) => document.getElementById(id);
const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const icon = (name) => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${lucide[name]}</svg>`;
const reducedMotion = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

function mulberry32(seed) {
  return function () {
    seed |= 0; seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/* ------------------------------------------------------------------ the invented history */

const HOUR = 3600000, DAY = 24 * HOUR;
// Every time here is the invented PC's local time, held as UTC.
const TODAY = Date.UTC(2026, 11, 29);
const NOW = TODAY + 21 * HOUR + 20 * 60000;
// From a Saturday, so the heat map is one whole block of 26 weeks.
const DAYS = 179;

const DRIVES = [
  { name: 'Example QLC 512GB', id: '****************001.', disk: 1, letter: 'C:', rated: 150, written: 34, poh: 11800, cycles: 1180, unsafe: 44, gb: 70, temp: 37, warn: 87, size: 510.8e9, free: [0.24, 0.17], factor: 0.65 },
];
const UNRECORDED = [DAYS - 120, DAYS - 118], CLEANUP = DAYS - 50;
const UNSAFE = [DAYS - 140, DAYS - 75, DAYS - 9];

const RUNS = [];
{
  const rnd = mulberry32(20261205);
  const gauss = () => Math.sqrt(-2 * Math.log(1 - rnd())) * Math.cos(2 * Math.PI * rnd());
  for (const d of DRIVES) Object.assign(d, { tb: d.written, readTb: d.written * 1.12, readings: [] });
  for (let day = 0; day < DAYS; day++) {
    const date = TODAY - (DAYS - 1 - day) * DAY;
    if (date !== TODAY && !UNSAFE.includes(day) && rnd() < 0.08) continue; // off all day
    const first = 8 + Math.floor(rnd() * 3), last = 21 + Math.floor(rnd() * 3);
    const target = DRIVES.map((d) => d.gb * Math.exp(0.45 * gauss()) * (rnd() < 0.05 ? 4 : 1));
    for (const d of DRIVES) { d.cycles++; if (UNSAFE.includes(day)) d.unsafe++; }
    for (let hour = first; hour <= last; hour++) {
      const at = date + hour * HOUR + 7 * 60000;
      if (at > NOW) break;
      DRIVES.forEach((d, i) => {
        const gb = (target[i] / (last - first + 1)) * (0.4 + 1.2 * rnd());
        d.tb += gb / 1000;
        d.readTb += (gb / 1000) * (0.9 + 0.6 * rnd());
        d.poh++;
      });
      if (day >= UNRECORDED[0] && day <= UNRECORDED[1]) continue;
      const failed = rnd() < 0.003;
      RUNS.push({ at, trigger: hour === first ? 'Sign-in' : 'Hourly', status: failed ? 'Failed' : 'OK', drives: failed ? 0 : 1, ms: 180 + Math.floor(rnd() * 260), backup: hour === first && !failed ? 'OK' : '–', notes: failed ? 'The drive did not answer.' : '' });
      if (failed) continue;
      for (const d of DRIVES) {
        const temp = Math.round(d.temp + 7 * Math.sin(((hour - 8) / 14) * Math.PI) + 2 * gauss());
        const free = d.size * (d.free[0] + ((d.free[1] - d.free[0]) * day) / DAYS + (d.letter === 'C:' && day >= CLEANUP ? 0.06 : 0) + 0.003 * gauss());
        d.readings.push({ at, day: date, tb: d.tb, readTb: d.readTb, temp, free, poh: d.poh, unsafe: d.unsafe });
      }
    }
  }
}

/** A drive's days, as WriteHistory.Daily makes them from its running totals: known, off (a true zero) or unknown. */
function daily(d) {
  const byDay = new Map();
  for (const r of d.readings) byDay.set(r.day, r);
  const out = [];
  let before = d.readings[0], gap = false;
  for (let i = 0; i < DAYS; i++) {
    const day = TODAY - (DAYS - 1 - i) * DAY;
    const r = byDay.get(day);
    if (!r) {
      // The PC ran on these days and nothing read the drives.
      const unknown = i >= UNRECORDED[0] && i <= UNRECORDED[1];
      if (day < d.readings[0].day) continue;
      gap ||= unknown;
      out.push({ day, state: unknown ? 'unknown' : 'off', bytes: 0, read: 0 });
      continue;
    }
    out.push({ day, state: 'known', bytes: (r.tb - before.tb) * 1e12, read: (r.readTb - before.readTb) * 1e12, spans: gap, covers: gap ? Math.round((r.day - before.day) / DAY) : 1 });
    before = r;
    gap = false;
  }
  return out;
}

const addDays = (n) => TODAY + n * DAY;
/** The pace over the last `window` days, and when it meets the rating (Query/Projection.cs). */
function pace(d, window) {
  const last = d.readings.at(-1);
  const from = d.readings.findLast((r) => r.at <= NOW - window * DAY) ?? d.readings[0];
  const rate = (last.tb - from.tb) / ((last.at - from.at) / DAY);
  return { rate, end: addDays(Math.ceil((d.rated - last.tb) / rate)) };
}

for (const d of DRIVES) {
  d.last = d.readings.at(-1);
  d.days = daily(d);
  d.p30 = pace(d, 30);
  d.p90 = pace(d, 90);
  d.used = (d.last.tb / d.rated) * 100;
  d.own = Math.floor(d.used * d.factor);
}

/* ------------------------------------------------------------------ the app's words (View/Format.cs) */

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const LONG_MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const num = (v, d = 0) => v.toLocaleString('en-US', { minimumFractionDigits: d, maximumFractionDigits: d });
const two = (n) => String(n).padStart(2, '0');
const iso = (t) => new Date(t).toISOString().slice(0, 10);
const clock = (t) => { const d = new Date(t); return `${two(d.getUTCHours())}:${two(d.getUTCMinutes())}`; };
const stamp = (t) => `${iso(t)} ${clock(t)}`;
const dayShort = (t) => { const d = new Date(t); return `${d.getUTCDate()} ${MONTHS[d.getUTCMonth()]}`; };
const dayLong = (t) => { const d = new Date(t); return `${WEEKDAYS[d.getUTCDay()]}, ${d.getUTCDate()} ${LONG_MONTHS[d.getUTCMonth()]} ${d.getUTCFullYear()}`; };

/** Decimal bytes, as endurance ratings count them. */
function bytesParts(b) {
  if (b >= 1e12) return [num(b / 1e12, b >= 1e14 ? 0 : 2), 'TB'];
  if (b >= 1e9) return [num(b / 1e9, b >= 1e11 ? 0 : 1), 'GB'];
  if (b >= 1e6) return [num(b / 1e6), 'MB'];
  return [num(b), 'B'];
}
const bytes = (b) => bytesParts(b).join(' ');
const byteTick = (b) => { if (b === 0) return '0 B'; const [n, u] = b >= 1e12 ? [b / 1e12, 'TB'] : [b / 1e9, 'GB']; return `${Number(n.toFixed(2))} ${u}`; };

/* ------------------------------------------------------------------ drawing */

const widthOf = (id, least = 380) => Math.max(least, $(id).clientWidth);

/** Five round ticks from zero to at least `max` (View/Charts.cs, ChartScale). */
function niceTop(max) {
  const raw = max / 4, p = 10 ** Math.floor(Math.log10(raw));
  for (const m of [1, 1.5, 2, 2.5, 3, 3.5, 4, 5, 6, 7, 7.5, 8, 10]) if (m * p >= raw - 1e-9) return m * p * 4;
  return 40 * p;
}

/** Monotone cubic (Fritsch-Carlson) through points. */
function curve(pts) {
  const n = pts.length, dx = [], m = [], t = [];
  if (n < 2) return n ? `M${pts[0][0]},${pts[0][1]}` : '';
  for (let i = 0; i < n - 1; i++) { dx[i] = pts[i + 1][0] - pts[i][0]; m[i] = (pts[i + 1][1] - pts[i][1]) / dx[i]; }
  t[0] = m[0]; t[n - 1] = m[n - 2];
  for (let i = 1; i < n - 1; i++) t[i] = m[i - 1] * m[i] <= 0 ? 0 : (m[i - 1] + m[i]) / 2;
  for (let i = 0; i < n - 1; i++) {
    if (m[i] === 0) { t[i] = 0; t[i + 1] = 0; continue; }
    const a = t[i] / m[i], b = t[i + 1] / m[i], h = a * a + b * b;
    if (h > 9) { const k = 3 / Math.sqrt(h); t[i] = k * a * m[i]; t[i + 1] = k * b * m[i]; }
  }
  const f = (v) => v.toFixed(1);
  let d = `M${f(pts[0][0])},${f(pts[0][1])}`;
  for (let i = 0; i < n - 1; i++) {
    const h = dx[i] / 3;
    d += `C${f(pts[i][0] + h)},${f(pts[i][1] + h * t[i])} ${f(pts[i + 1][0] - h)},${f(pts[i + 1][1] - h * t[i + 1])} ${f(pts[i + 1][0])},${f(pts[i + 1][1])}`;
  }
  return d;
}

/** Labels on round dates: a week, a month, half a year or a year apart (View/TimeTicks.cs). */
function timeTicks(from, to, most) {
  const span = (to - from) / DAY;
  for (const step of [1, 2, 7, 14]) {
    if (span / step > most) continue;
    const out = [];
    // Counted back from the last day, so the axis ends on a named one.
    for (let t = Math.floor(to / DAY) * DAY; t >= from; t -= step * DAY) out.unshift([t, dayShort(t)]);
    return out;
  }
  for (const step of [1, 3, 6, 12, 24, 60, 120, 240]) {
    const s = new Date(from), out = [];
    let month = s.getUTCFullYear() * 12 + Math.floor(s.getUTCMonth() / step) * step;
    if (step >= 12) month = Math.floor(s.getUTCFullYear() / (step / 12)) * step;
    for (; ; month += step) {
      const t = Date.UTC(Math.floor(month / 12), month % 12, 1);
      if (t > to) break;
      if (t < from) continue;
      const y = Math.floor(month / 12), m = month % 12;
      out.push([t, step >= 12 ? String(y) : m === 0 || out.length === 0 ? `${MONTHS[m]} ${y}` : MONTHS[m]]);
    }
    if (out.length <= most) return out;
  }
  return [];
}

/**
 * A line over time (Charting/TimeLineChart.cs): broken into runs, with dashed
 * reference lines and dashed paces ahead of the data. `hits` are the points a
 * pointer can rest on. `totals` are Onyx's mark for several days' total: a
 * hollow dot on the line and its label above, never a spike.
 */
function timeLine(id, { runs, from, to, min = 0, max, tick, tip, refs = [], ahead = [], totals = [], label, height = 300 }) {
  const W = widthOf(id), H = height, L = 72, R = 14, T = totals.length ? 38 : 14, B = 32;
  const top = niceTop(max - min);
  const x = (t) => L + ((t - from) / (to - from)) * (W - L - R);
  const y = (v) => H - B - ((v - min) / top) * (H - B - T);
  let s = '';
  for (let i = 0; i <= 4; i++) {
    const v = (top * i) / 4, gy = y(min + v);
    s += `<line x1="${L}" x2="${W - R}" y1="${gy}" y2="${gy}" stroke="var(--grid)"/><text x="${L - 10}" y="${gy + 5}" text-anchor="end">${tick(min + v)}</text>`;
  }
  for (const [t, text] of timeTicks(from, to, Math.max(2, Math.floor((W - L - R) / 105)))) {
    // A label at an edge moves inward; it is never cut off.
    const half = text.length * 4.2, cx = Math.min(W - half, Math.max(L + half - 20, x(t)));
    s += `<text x="${cx.toFixed(1)}" y="${H - 8}" text-anchor="middle">${text}</text>`;
  }
  const lines = runs.map((run) => {
    const pts = run.map((p) => [x(p.at), y(p.v)]);
    if (pts.length === 1) return `<circle cx="${pts[0][0]}" cy="${pts[0][1]}" r="2.5" fill="var(--accent)"/>`;
    const d = curve(pts);
    return `<path d="${d}L${pts.at(-1)[0].toFixed(1)},${y(min)}L${pts[0][0].toFixed(1)},${y(min)}Z" fill="url(#g-${id})"/><path d="${d}" fill="none" stroke="var(--accent)" stroke-width="2" stroke-linejoin="round"/>`;
  }).join('');
  const paces = ahead.map((a) => `<line x1="${x(a.from.at)}" y1="${y(a.from.v)}" x2="${x(a.to.at)}" y2="${y(a.to.v)}" stroke="${a.color}" stroke-width="2" stroke-dasharray="8 6"/>`).join('');
  const marks = refs.map((r) => `<line x1="${L}" x2="${W - R}" y1="${y(r.v)}" y2="${y(r.v)}" stroke="${r.color}" stroke-width="1.5" stroke-dasharray="6 5"/><text class="ref" x="${W - R - 4}" y="${y(r.v) - 7}" text-anchor="end" style="fill:${r.color}">${r.label}</text>`).join('');
  const sums = totals.map((t) => {
    const cx = x(t.at), half = t.label.length * 4.2;
    return `<line x1="${cx}" x2="${cx}" y1="${T - 14}" y2="${y(min)}" stroke="var(--border-strong)" stroke-dasharray="2 3"/><text x="${Math.min(W - R - half, Math.max(L + half, cx))}" y="${T - 20}" text-anchor="middle">${t.label}</text><circle cx="${cx}" cy="${y(min)}" r="4.5" fill="var(--surface)" stroke="var(--accent)" stroke-width="2"/>`;
  }).join('');
  // Each point answers for the ground halfway to its neighbours, inside its own run.
  const hits = runs.map((run) => run.map((p, i) => {
    const cx = x(p.at);
    const a = i ? (x(run[i - 1].at) + cx) / 2 : cx - 3, b = i < run.length - 1 ? (x(run[i + 1].at) + cx) / 2 : cx + 3;
    return `<rect x="${a.toFixed(1)}" y="${T}" width="${Math.max(1, b - a).toFixed(1)}" height="${H - B - T}" fill="transparent" data-tip="${esc(tip(p))}" data-at="${cx.toFixed(1)},${y(p.v).toFixed(1)}"/>`;
  }).join('')).join('');
  $(id).innerHTML = `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(label)}">
    <defs><linearGradient id="g-${id}" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="var(--accent)" stop-opacity="0.42"/><stop offset="1" stop-color="var(--accent)" stop-opacity="0.02"/></linearGradient></defs>
    ${s}<g class="reveal">${lines}${paces}</g>${marks}${sums}${cursor(T, H - B)}${hits}</svg>`;
}

/** The dashed line and dot that follow the pointer (see wireTooltip). */
const cursor = (top, bottom) => `<g class="cursor" visibility="hidden"><line y1="${top}" y2="${bottom}" stroke="var(--accent)" stroke-dasharray="4 4"/><circle r="5" fill="var(--accent)" stroke="var(--surface)" stroke-width="2"/></g>`;

const tipHead = (title, value) => `<b>${title}</b><span class="tip-value">${value}</span>`;

/** Splits points where the time between two is longer than `most`: a gap is a gap, never a slope. */
function split(points, most) {
  const runs = [];
  points.forEach((p, i) => { if (!i || p.at - points[i - 1].at > most) runs.push([]); runs.at(-1).push(p); });
  return runs;
}

/** One reading a day, its last. */
const lastPerDay = (readings) => [...new Map(readings.map((r) => [r.day, r])).values()];

function countUp(root) {
  if (reducedMotion()) return;
  root.querySelectorAll('[data-count]').forEach((el) => {
    const final = el.dataset.count, to = parseFloat(final.replace(/,/g, '')), decimals = (final.split('.')[1] ?? '').length;
    const start = performance.now();
    const step = (t) => {
      const p = Math.min(1, Math.max(0, (t - start) / 850));
      el.textContent = p < 1 ? num(to * (1 - 2 ** (-10 * p)), decimals) : final;
      if (p < 1) requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
  });
}

function card({ mark, label, value, unit = '', sub = [], bar, tip, accent, badge }) {
  return `<div class="stat"${tip ? ` data-tip="${esc(tip)}" tabindex="0"` : ''}>
    <div class="stat-label">${icon(mark)}${label}</div>
    <div class="stat-value${accent ? ' accent' : ''}"><span${/^[\d,.]+$/.test(value) ? ` data-count="${value}"` : ''}>${value}</span>${unit ? `<small>${unit}</small>` : ''}</div>
    ${bar === undefined ? '' : `<div class="bar"><span style="width:${Math.max(1.5, Math.min(100, bar)).toFixed(1)}%"></span></div>`}
    ${badge ? `<span class="badge ok">${badge}</span>` : ''}${sub.map((x) => `<div class="stat-sub">${x}</div>`).join('')}</div>`;
}

/* ------------------------------------------------------------------ one drive */

function drawCards(d) {
  const years = [d.p30.end, d.p90.end].map((t) => new Date(t).getUTCFullYear()).sort();
  $('drive-name').textContent = d.name;
  $('v-cards').innerHTML = [
    { mark: 'gauge', label: 'Life used by writes', value: num(d.used, 1), unit: '%', accent: true, bar: d.used, sub: [`${bytes(d.last.tb * 1e12)} of ${num(d.rated)} TBW written`], tip: "Bytes written against the maker's endurance rating. Terabytes are decimal (10^12 bytes), as ratings are; HWiNFO and similar tools show binary ones, about 10% lower for the same bytes." },
    { mark: 'heartPulse', label: "Drive's own estimate", value: num(d.own), unit: '% used', bar: d.own, tip: "The drive's own Percentage Used, worked out by its maker. It moves in whole steps and can pass 100%." },
    { mark: 'trendingUp', label: 'Pace', value: num(d.p30.rate * 1000, 1), unit: ' GB/day', sub: ['Over the last 30 days', `Rating met ${years[0] === years[1] ? years[0] : `${years[0]} to ${years[1]}`}`], tip: "When the 30-day and the 90-day pace meet the rating; the Life chart has the dates. The rating is the warranty's limit, not a failure date." },
    { mark: 'thermometer', label: 'Temperature', value: num(d.last.temp), unit: '°C', bar: (d.last.temp / d.warn) * 100, sub: [`The drive warns at ${d.warn}°C`] },
    { mark: 'layers', label: 'Spare blocks', value: '100', unit: '%', sub: ['The drive warns at 5%'] },
    { mark: 'clock', label: 'Power-on time', value: num(d.last.poh), unit: ' h', sub: [`Over ${num(d.cycles)} power cycles`] },
    { mark: 'zapOff', label: 'Unsafe shutdowns', value: num(d.last.unsafe), tip: 'Times the drive lost power without being told first, over its whole life.' },
    { mark: 'triangleAlert', label: 'Media errors', value: '0', tip: 'Data the drive could not read back, over its whole life.' },
  ].map(card).join('');
  countUp($('v-cards'));
}

function drawLife(d) {
  const points = lastPerDay(d.readings).map((r) => ({ at: r.at, v: r.tb }));
  const last = points.at(-1);
  // A pace that meets the rating more than 15 years ahead is cut there.
  const horizon = NOW + 15 * 365.25 * DAY;
  const ahead = [[d.p30, 'var(--accent-bright)'], [d.p90, 'var(--text-dim)']].map(([p, color]) => {
    const at = Math.min(p.end, horizon);
    return { from: last, to: { at, v: last.v + ((d.rated - last.v) * (at - last.at)) / (p.end - last.at) }, color };
  });
  timeLine('v-life', {
    runs: [points], from: points[0].at, to: Math.max(...ahead.map((a) => a.to.at)), max: d.rated,
    tick: (v) => `${num(v)} TB`, tip: (p) => tipHead(dayLong(p.at), `${num(p.v, 2)} TB written`), ahead,
    refs: [{ v: d.rated, label: `${num(d.rated)} TBW rating`, color: 'var(--text-dim)' }],
    label: `${d.name}: ${num(last.v, 2)} TB written of ${num(d.rated)} TBW, with two paces drawn ahead to the rating`,
  });
  $('life-note').textContent = `${bytes(last.v * 1e12)} of ${num(d.rated)} TBW written (${num(d.used, 1)}%). At the last 30 days' pace (${bytes(d.p30.rate * 1e12)} a day) the rating is reached ${iso(d.p30.end)}. At the last 90 days' pace (${bytes(d.p90.rate * 1e12)} a day) the rating is reached ${iso(d.p90.end)}. TBW is the warranty's limit, not a failure date.`;
}

/** The last `n` days of a list; all of them for 0. */
const range = (id) => Number($(id).value);

/** What the per-day chart counts: 'bytes' (written, where it opens) or 'read'. One at a time, each on its own scale. */
let measure = 'bytes';

function drawWrites(d) {
  const reads = measure === 'read', [title, verb, noun, other] = reads ? ['Read per day', 'read', 'reads', 'Written'] : ['Written per day', 'written', 'writes', 'Read'];
  const n = range('r-writes'), days = n ? d.days.slice(-n) : d.days, own = (x) => (x.spans ? 0 : x[measure]);
  $('writes-title').textContent = title;
  timeLine('v-writes', {
    runs: [days.map((x) => ({ at: x.day, v: own(x), x }))], from: days[0].day, to: days.at(-1).day, max: Math.max(...days.map(own)), tick: byteTick,
    totals: days.filter((x) => x.spans).map((x) => ({ at: x.day, label: overDays(x, measure) })),
    tip: ({ x }) => {
      if (x.state === 'unknown') return `<b>${dayLong(x.day)}</b>Not recorded`;
      const note = x.state === 'off' ? 'The drive was off all day' : x.spans ? `Includes ${noun} from the unrecorded stretch before it` : '';
      return tipHead(dayLong(x.day), x.spans ? overDays(x, measure) : bytes(x[measure])) + (x.state === 'known' ? `<div class="row">${other}<span>${bytes(x[reads ? 'bytes' : 'read'])}</span></div>` : '') + (note ? `<small>${note}</small>` : '');
    },
    label: `${d.name}: bytes ${verb} per day over ${days.length} days`,
  });
  const single = days.filter((x) => x.state !== 'unknown' && !x.spans), total = single.reduce((s, x) => s + x[measure], 0);
  const busiest = single.reduce((a, b) => (b[measure] > a[measure] ? b : a)), unknown = days.filter((x) => x.state === 'unknown').length;
  $('writes-note').textContent = `${bytes(total)} over ${single.length} days with a reading, ${bytes(total / single.length)} a day on average. Busiest: ${dayLong(busiest.day)}, ${bytes(busiest[measure])}.`
    + (unknown ? ` ${unknown} days have no reading.` : '')
    + days.filter((x) => x.spans).map((x) => ` Left out: ${dayLong(x.day)}, ${bytes(x[measure])} ${verb} over ${x.covers} days and counted at once.`).join('');
}

function drawTemp(d) {
  const from = NOW - range('r-temp') * DAY;
  const points = d.readings.filter((r) => r.at >= from).map((r) => ({ at: r.at, v: r.temp }));
  const low = Math.min(...points.map((p) => p.v)), high = Math.max(...points.map((p) => p.v));
  timeLine('v-temp', {
    runs: split(points, 2 * HOUR + 1), from, to: NOW, min: Math.floor((low - 1) / 10) * 10, max: Math.max(high, d.warn),
    tick: (v) => `${num(v)}°C`, tip: (p) => tipHead(`${dayLong(p.at)}, ${clock(p.at)}`, `${p.v}°C`),
    refs: [{ v: d.warn, label: `Warns at ${d.warn}°C`, color: 'var(--warning)' }],
    label: `${d.name}: temperature every hour, highest ${high}°C against a warning at ${d.warn}°C`,
  });
  $('temp-note').textContent = `Highest ${high}°C, lowest ${low}°C, over ${points.length} readings.`;
}

function drawFree(d) {
  const n = range('r-free'), points = lastPerDay(d.readings).filter((r) => !n || r.at >= NOW - n * DAY).map((r) => ({ at: r.at, v: r.free }));
  const line = d.size * 0.1, near = Math.min(...points.map((p) => p.v)) < line * 1.5, last = points.at(-1).v;
  timeLine('v-free', {
    runs: split(points, 48 * HOUR + 1), from: n ? NOW - n * DAY : points[0].at, to: NOW, max: Math.max(near ? line : 0, ...points.map((p) => p.v)), tick: byteTick,
    tip: (p) => tipHead(dayLong(p.at), `${bytes(p.v)} free`),
    refs: near ? [{ v: line, label: '10% free', color: 'var(--warning)' }] : [],
    label: `${d.letter} ${bytes(last)} free of ${bytes(d.size)}`,
  });
  $('free-note').textContent = `${d.letter} ${bytes(last)} free of ${bytes(d.size)} (${num((last / d.size) * 100, 1)}%)`;
}

/** The legend's squares: hover one to light its days, click to keep it. */
const heatSquares = (ramp) => `<span class="hm-squares">${ramp.map((c, i) => `<button type="button" data-step="${i}" aria-pressed="false" style="background:${c}"></button>`).join('')}</span>`;

/**
 * A heat map's key, as the app's (Onyx's HeatmapKey): the lit step's days stand
 * out in every block, and the summary says how many there are and what they span.
 */
function wireHeat(el, max, fmt, root = false) {
  const cells = [...el.querySelectorAll('.hm-cell')], squares = [...el.querySelectorAll('.hm-squares button')];
  const line = el.querySelector('.hm-foot > span'), rest = line.innerHTML;
  const edge = (n) => fmt(max * (root ? (n * n) / 25 : n / 5));
  const say = (n) => {
    const count = cells.filter((c) => c.dataset.step === String(n)).length, days = `${count} ${count === 1 ? 'day' : 'days'}`;
    return n === 0 ? `${days} at ${fmt(0)}` : n === 1 ? `${days} up to ${edge(1)}` : n === 5 ? `${days} over ${edge(4)}` : `${days} between ${edge(n - 1)} and ${edge(n)}`;
  };
  let hovered = null, kept = null;
  const paint = () => {
    const lit = hovered ?? kept;
    el.classList.toggle('hm-lit', lit !== null);
    cells.forEach((c) => c.classList.toggle('on', lit !== null && c.dataset.step === String(lit)));
    squares.forEach((s, i) => { s.classList.toggle('on', i === lit); s.setAttribute('aria-pressed', String(i === kept)); });
    if (lit === null) line.innerHTML = rest;
    else line.textContent = `${say(lit)} · ${kept === lit ? 'click again to clear' : 'click to keep'}`;
  };
  const hover = (n) => { if (hovered !== n) { hovered = n; paint(); } };
  squares.forEach((s, i) => {
    s.setAttribute('aria-label', `Show the ${say(i)}`);
    s.addEventListener('pointerenter', () => hover(i));
    s.addEventListener('focus', () => { if (s.matches(':focus-visible')) hover(i); });
    s.addEventListener('blur', () => hover(null));
    s.addEventListener('click', () => { kept = kept === i ? null : i; paint(); });
  });
  el.querySelector('.hm-squares').addEventListener('pointerleave', () => hover(null));
  paint(); // a map drawn over a lit one starts unlit
}

/** "375 GB over 4 days" (View/DailyBytes.cs). */
const overDays = (x, key = 'bytes') => `${bytes(x[key])} over ${x.covers} days`;

function drawHeat(d) {
  // Fifths of the busiest day that is one day; a zero has a step of its own (View/Heatmap.cs).
  const max = Math.max(...d.days.filter((x) => !x.spans).map((x) => x.bytes));
  const step = (v) => (v <= 0 ? 0 : Math.min(5, Math.max(1, Math.ceil((v / max) * 5))));
  const byDay = new Map(d.days.map((x) => [x.day, x])), first = d.days[0].day;
  // Weeks run Saturday to Friday; blocks of 26 weeks from the first reading.
  const sat = (t) => t - ((new Date(t).getUTCDay() + 1) % 7) * DAY;
  let html = '';
  for (let start = sat(first); start <= TODAY; start += 26 * 7 * DAY) {
    const from = Math.max(start, first), to = Math.min(start + 182 * DAY - DAY, TODAY);
    const inside = d.days.filter((x) => x.day >= from && x.day <= to);
    let cells = '<span></span>', month = -1;
    for (let w = 0; w < 26; w++) {
      const t = Math.max(start + w * 7 * DAY, first), m = new Date(t).getUTCMonth();
      cells += `<span class="hm-month">${t <= TODAY && m !== month ? MONTHS[m] : ''}</span>`;
      month = m;
    }
    ['Sat', 'Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri'].forEach((name, row) => {
      cells += `<span class="hm-day">${name}</span>`;
      for (let w = 0; w < 26; w++) {
        const t = start + (w * 7 + row) * DAY, x = byDay.get(t);
        if (!x) cells += '<span></span>';
        // Several days' total is no day's own: no colour, and its tooltip says it.
        else if (x.spans) cells += `<span class="hm-cell hm-none" data-tip="${esc(tipHead(dayLong(t), overDays(x)))}"></span>`;
        else if (x.state === 'unknown') cells += `<span class="hm-cell hm-none" data-tip="${esc(`<b>${dayLong(t)}</b>No data`)}"></span>`;
        else cells += `<span class="hm-cell fade${t === TODAY ? ' today' : ''}" data-step="${step(x.bytes)}" style="background:var(--hm-${step(x.bytes)})" data-tip="${esc(tipHead(dayLong(t), bytes(x.bytes)) + (x.state === 'known' ? `<div class="row">Read<span>${bytes(x.read)}</span></div>` : '<small>The drive was off all day</small>'))}"></span>`;
      }
    });
    const label = `${dayShort(from)} - ${dayShort(to)} ${new Date(to).getUTCFullYear()}`;
    html += `<div class="hm-head"><b>${label}</b><span>${bytes(inside.reduce((s, x) => s + (x.spans ? 0 : x.bytes), 0))}</span></div><div class="hm" role="img" aria-label="Bytes written a day, ${label}">${cells}</div>`;
  }
  const own = d.days.filter((x) => !x.spans), active = own.filter((x) => x.bytes > 0).length;
  $('v-heat').innerHTML = `${html}<div class="hm-foot"><span>${bytes(own.reduce((s, x) => s + x.bytes, 0))} written across ${active} active days since ${iso(first)}${d.days.filter((x) => x.spans).map((x) => `, and ${overDays(x)} counted at once`).join('')}</span>
    <span class="hm-scale">Less ${heatSquares([0, 1, 2, 3, 4, 5].map((i) => `var(--hm-${i})`))} More</span></div>`;
  wireHeat($('v-heat'), max, bytes);
}

/* ------------------------------------------------------------------ apps */

// The demo's apps on the system drive (DemoCommand.DemoApps), as shares of its last 60 days; colours as Core/Naming/AppColors.cs.
const APPS = [
  ['Windows', 26, 14, '#8E7CC3'], ['Microsoft Edge', 17, 12, '#0078D7'], ['Google Drive', 8, 5, '#E8AA00'], ['VS Code', 7, 6, '#007ACC'],
  ['System and Windows Update', 8.4, 5.3, '#0067B8'], ['Node.js', 5, 5, '#68A063'], ['Windows Defender', 4, 22, '#4CC2FF'], ['Docker', 4, 3, '#F59E0B'],
  ['Windows Search', 3, 4, '#3FA9F5'], ['Discord', 3, 3, '#5865F2'], ['Firefox', 2, 2, '#FF7139'], ['File Explorer', 1.5, 3, '#EC4899'],
];
function drawApps(by) {
  const recent = drive.days.slice(-60), sum = (key) => recent.reduce((s, x) => s + (x[key] || 0), 0);
  const both = (a) => `Written ${bytes((sum('bytes') * a[1]) / APPS.reduce((s, x) => s + x[1], 0))}<br>Read ${bytes((sum('read') * a[2]) / APPS.reduce((s, x) => s + x[2], 0))}`;
  const at = by === 'r' ? 2 : 1;
  const total = recent.reduce((sum, x) => sum + ((by === 'r' ? x.read : x.bytes) || 0), 0), all = APPS.reduce((sum, a) => sum + a[at], 0);
  const top = [...APPS].sort((a, b) => b[at] - a[at]).slice(0, 10);
  $('v-apps').innerHTML = top.map((a) => {
    const value = bytes((total * a[at]) / all);
    return `<div class="rank-row" data-tip="${esc(`<b>${a[0]}</b><br>${both(a)}`)}"><span>${a[0]}</span><div><i style="width:${((a[at] / top[0][at]) * 100).toFixed(1)}%;background:${a[3]}"></i></div><b>${value}</b></div>`;
  }).join('');
}

/* ------------------------------------------------------------------ free space and notifications */

function drawRings() {
  $('v-rings').innerHTML = DRIVES.map((d) => {
    const free = d.last.free / d.size, low = free < 0.1, r = 42, round = 2 * Math.PI * r;
    return `<div class="ring-card"><div class="ring" role="img" aria-label="${d.letter} ${num(free * 100, 1)}% free">
      <svg viewBox="0 0 100 100"><circle cx="50" cy="50" r="${r}" fill="none" stroke-width="12" stroke="var(--${low ? 'warning' : 'accent'})" stroke-opacity="0.35"/>
        <circle class="ring-fill" cx="50" cy="50" r="${r}" fill="none" stroke-width="12" stroke="var(--${low ? 'warning' : 'accent'})" stroke-dasharray="${((1 - free) * round).toFixed(2)} ${round.toFixed(2)}" transform="rotate(-90 50 50)"/></svg>
      <div class="ring-centre"><b${low ? ' style="color:var(--warning)"' : ''}>${num(free * 100, 1)}%</b><span>free</span></div></div>
      <div><b class="ring-name">${d.letter}</b><div>${d.name}</div><div class="ring-bytes">${bytes(d.last.free)} free of ${bytes(d.size)}</div></div></div>`;
  }).join('');
}

// Query/Alerts.cs's and Query/HeavyUse.cs's own words.
const ALERTS = {
  media: ['Example QLC 512GB: 2 new media errors', 'Data the drive could not read back. Back up what matters on it now.'],
  spare: ['Example QLC 512GB is running out of spare blocks', 'Spare is at 5%, at or below the 5% the drive warns at. Back up what matters on it now.'],
  hot: ['Example QLC 512GB ran hot', 'It spent 6 more minutes above its warning temperature.'],
  wear: ['Example QLC 512GB has written 80% of its rating', '80.1% of its rated endurance (TBW) is written.'],
  heavy: ['Example QLC 512GB: 182 GB written today', "Its usual day is 61.4 GB. If you did not expect it, Task Manager's Disk column shows what is using the drive now."],
};
function drawToast(key) {
  const [title, body] = ALERTS[key];
  $('v-toast').innerHTML = `<div class="toast"><div class="toast-app"><img src="/favicon.svg" alt="" width="16" height="16">NAND Watch</div><b>${title}</b><p>${body}</p></div>`;
}

const toggles = [true, true];
function drawTray() {
  $('v-tray-tip').innerHTML = `NAND Watch\n${DRIVES.map((d) => `${d.letter} ${bytes(d.days.at(-1).bytes)} written today, ${bytes(d.days.at(-2).bytes)} yesterday`).join('\n')}`;
  const row = (text, i) => (i === undefined ? `<div class="mi"><span class="ck"></span>${text}</div>`
    : `<button type="button" class="mi" role="checkbox" aria-checked="${toggles[i]}" data-toggle="${i}"><span class="ck">${toggles[i] ? icon('check') : ''}</span>${text}</button>`);
  $('v-menu').innerHTML = `${row('Open NAND Watch')}${row('Sync now')}<hr>${row('Start at login', 0)}${row('Notify when a drive needs attention', 1)}<hr>${row('Exit')}`;
}
$('v-menu').addEventListener('click', (e) => {
  const b = e.target.closest('[data-toggle]');
  if (!b) return;
  toggles[b.dataset.toggle] = !toggles[b.dataset.toggle];
  drawTray();
  $('v-menu').querySelector(`[data-toggle="${b.dataset.toggle}"]`).focus();
});

/* ------------------------------------------------------------------ tables */

/** Sorted by a column's value, empty ones last either way (Onyx's Tables). */
function sorted(rows, sort, value) {
  return rows.slice().sort((a, b) => {
    const x = value(a, sort.key), y = value(b, sort.key);
    if (x === null || y === null) return (x === null) - (y === null);
    const r = typeof x === 'string' ? x.localeCompare(y) : x - y;
    return sort.desc ? -r : r;
  });
}
const heads = (cols, sort) => cols.map(([key, label, right, tip]) => {
  const on = sort.key === key;
  return `<th class="${right ? 'num' : ''}" aria-sort="${on ? (sort.desc ? 'descending' : 'ascending') : 'none'}"><button type="button" data-sort="${key}"${tip ? ` data-tip="${esc(tip)}"` : ''}>${esc(label)}${on ? (sort.desc ? ' ↓' : ' ↑') : ''}</button></th>`;
}).join('');
/** Headers that sort: a new column starts at its top, words from A. */
function wireSort(el, sort, words, redraw) {
  el.querySelectorAll('[data-sort]').forEach((b) => b.addEventListener('click', () => {
    const key = b.dataset.sort, at = [...el.querySelectorAll('[data-sort]')].indexOf(b);
    Object.assign(sort, sort.key === key ? { desc: !sort.desc } : { key, desc: !words.includes(key) });
    redraw();
    el.querySelectorAll('[data-sort]')[at]?.focus();
  }));
}

const storageSort = { key: 'level', desc: true };
const at = (ago, hour = 14) => TODAY - (ago - 1) * DAY + hour * HOUR + 9 * 60000;
const STORAGE = [
  { disk: 'Example QLC 512GB (disk 1)', rows: [
    { event: 'I/O retried', from: 'disk, event 153', level: 3, count: 2, first: at(60), last: at(41) },
    { event: 'Reset issued to the device', from: 'stornvme, event 129', level: 3, count: 1, first: at(41), last: at(41) }] },
  { disk: 'Disk 2', note: 'Not one of the drives this app reads: removable, or no longer attached.', rows: [
    { event: 'Bad block', from: 'disk, event 7', level: 2, count: 3, first: at(20), last: at(19) },
    { event: 'Failed to flush data; corruption may occur', from: 'Ntfs, event 140', level: 3, count: 1, first: at(19), last: at(19) }] },
];
function drawStorage() {
  const cols = [['event', 'Event'], ['level', 'Level'], ['count', 'Count', true], ['first', 'First', true], ['last', 'Last', true]];
  const el = $('v-storage');
  el.innerHTML = STORAGE.map((g) => `<h4>${g.disk}</h4>${g.note ? `<p class="note">${g.note}</p>` : ''}<div class="table-wrap"><table class="events"><thead><tr>${heads(cols, storageSort)}</tr></thead><tbody>
    ${sorted(g.rows, storageSort, (r, k) => (k === 'level' ? -r.level : r[k])).map((r) => `<tr><td data-tip="${esc(`<b>${r.event}</b>${r.from}`)}">${r.event}</td><td><span class="badge ${r.level < 3 ? 'bad' : 'warn'}">${r.level < 3 ? 'Error' : 'Warning'}</span></td><td class="num">${r.count}</td><td class="num mono">${stamp(r.first)}</td><td class="num mono">${stamp(r.last)}</td></tr>`).join('')}</tbody></table></div>`).join('');
  wireSort(el, storageSort, ['event'], drawStorage);
}

const shutdownSort = { key: 'day', desc: true };
function drawShutdowns() {
  const rows = UNSAFE.map((d, i) => ({ day: TODAY - (DAYS - 1 - d) * DAY, windows: i === 1 ? null : 1, a: 1 }));
  const drive = 'The drive lost power without being told first, from its own Unsafe Shutdowns counter. A count with no Windows record often means power was cut while Windows slept or hibernated.';
  const cols = [['day', 'Day', false, 'The day each was seen, which is the next start.'], ['windows', 'Windows', true, 'Windows did not shut down cleanly: Kernel-Power 41 or EventLog 6008.'], ['a', DRIVES[0].name, true, drive]];
  const el = $('v-shutdowns');
  el.innerHTML = `<div class="table-wrap"><table><thead><tr>${heads(cols, shutdownSort)}</tr></thead><tbody>${sorted(rows, shutdownSort, (r, k) => r[k]).map((r) =>
    `<tr><td class="mono">${iso(r.day)}</td><td class="num${r.windows ? '' : ' faint'}">${r.windows ?? '–'}</td><td class="num">+${r.a}</td></tr>`).join('')}</tbody></table></div>`;
  wireSort(el, shutdownSort, [], drawShutdowns);
}

const runSort = { key: 'at', desc: true };
const PAGE = 10;
let runPage = 1;
function drawSync() {
  const good = RUNS.findLast((r) => r.status === 'OK').at, backup = RUNS.findLast((r) => r.backup === 'OK').at;
  const ago = (t) => { const m = Math.round((NOW - t) / 60000); return m < 60 ? `${m} min ago` : `${Math.floor(m / 60)} h ago`; };
  $('v-sync').innerHTML = [
    { mark: 'history', label: 'Last good run', value: clock(good), badge: 'On schedule', sub: [`${stamp(good)} · ${ago(good)}`] },
    { mark: 'clock', label: 'Next run', value: '22:07', sub: ['Hourly at seven past, and at sign-in'] },
    { mark: 'database', label: 'Backup', value: clock(backup), sub: [`${stamp(backup)} · ${ago(backup)}`], tip: 'Written once a day and on Sync now, as one complete file.' },
    { mark: 'layers', label: 'Readings', value: num(DRIVES[0].readings.length), sub: [`Over ${num(DRIVES[0].readings.length)} runs since ${iso(DRIVES[0].readings[0].day)}`] },
  ].map(card).join('');
  countUp($('v-sync'));
}
function drawRuns() {
  const cols = [['at', 'Started'], ['trigger', 'Trigger'], ['status', 'Status'], ['drives', 'Drives', true], ['ms', 'Time', true], ['backup', 'Backup'], ['notes', 'Notes']];
  const pages = Math.ceil(RUNS.length / PAGE);
  const rows = sorted(RUNS, runSort, (r, k) => (r[k] === '' || r[k] === '–' ? null : r[k])).slice((runPage - 1) * PAGE, runPage * PAGE);
  const [first, last] = runSort.key === 'at' && runSort.desc ? [['Newest', 'Newer'], ['Older', 'Oldest']] : [['First', 'Previous'], ['Next', 'Last']];
  const near = [...new Set([1, runPage - 1, runPage, runPage + 1, pages])].filter((p) => p >= 1 && p <= pages);
  const step = (label, to, off) => `<button type="button" data-page="${to}"${off ? ' disabled' : ''}>${label}</button>`;
  const el = $('v-runs');
  el.innerHTML = `<div class="table-wrap"><table><thead><tr>${heads(cols, runSort)}</tr></thead><tbody>${rows.map((r) =>
    `<tr><td class="mono">${stamp(r.at)}</td><td class="dim">${r.trigger}</td><td><span class="badge ${r.status === 'OK' ? 'ok' : 'bad'}">${r.status}</span></td><td class="num">${r.drives}</td><td class="num dim">${r.ms} ms</td><td class="dim">${r.backup}</td><td class="dim">${r.notes}</td></tr>`).join('')}</tbody></table></div>
    <div class="pager"><span class="showing">Showing ${num((runPage - 1) * PAGE + 1)}-${num(Math.min(RUNS.length, runPage * PAGE))} of ${num(RUNS.length)} runs</span>
    ${step(first[0], 1, runPage === 1)}${step(first[1], runPage - 1, runPage === 1)}
    ${near.map((p, i) => `${i && p - near[i - 1] > 1 ? '<span class="gap">…</span>' : ''}<button type="button" data-page="${p}"${p === runPage ? ' aria-current="page"' : ''}>${p}</button>`).join('')}
    ${step(last[0], runPage + 1, runPage === pages)}${step(last[1], pages, runPage === pages)}</div>`;
  wireSort(el, runSort, ['trigger', 'status', 'backup', 'notes'], () => { runPage = 1; drawRuns(); });
  el.querySelectorAll('[data-page]').forEach((b) => b.addEventListener('click', () => {
    const label = b.textContent;
    runPage = Number(b.dataset.page);
    drawRuns();
    const same = [...el.querySelectorAll('.pager button')].find((x) => x.textContent === label && !x.disabled);
    (same ?? el.querySelector('[aria-current]')).focus();
  }));
}

function drawCli() {
  const line = (k, v) => `  <i>${k.padEnd(17)}</i>${v}`;
  $('v-cli').innerHTML = `<b>&gt; nandwatch stats --days 3</b>\n\n` + DRIVES.map((d) => [
    `<b>${d.name}</b>  (id ${d.id}, firmware DEMO1.0)`,
    line('Last reading', `${stamp(d.last.at)}, ${d.last.temp} C (warning ${d.warn} C)`),
    line('Health', `spare 100% (threshold 5%), no warning bits, 0 media errors, ${num(d.last.unsafe)} unsafe shutdowns, ${num(d.last.poh)} h on, 0 min above warning temperature`),
    line('Life used', `${num(d.last.tb, 2)} TB written of ${num(d.rated)} TBW = ${num(d.used, 1)}%; the drive's own estimate ${d.own}%`),
    line('Pace', `${bytes(d.p30.rate * 1e12)}/day over 30 days, rating reached ${iso(d.p30.end)}; ${bytes(d.p90.rate * 1e12)}/day over 90 days, rating reached ${iso(d.p90.end)}`),
    line('Written per day', d.days.slice(-3).map((x) => `${iso(x.day).slice(5)} ${x.state === 'off' ? 'off' : bytes(x.bytes)}`).join('  ')),
    line(d.letter, `${num((d.last.free / d.size) * 100, 1)}% free of ${num(d.size / 1e9, 1)} GB`),
  ].join('\n')).join('\n\n');
}

/* ------------------------------------------------------------------ wiring */

const drive = DRIVES[0];
function drawDrive() {
  drawCards(drive); drawLife(drive); drawWrites(drive); drawTemp(drive); drawFree(drive); drawHeat(drive);
}

/** A row of choices, one of them on: arrow keys move, as in any radio group. */
function radios(id, pick) {
  const all = [...$(id).querySelectorAll('[role="radio"]')];
  const choose = (b) => {
    all.forEach((x) => { x.setAttribute('aria-checked', String(x === b)); x.tabIndex = x === b ? 0 : -1; });
    pick(b);
  };
  all.forEach((b, i) => {
    b.tabIndex = i ? -1 : 0;
    b.addEventListener('click', () => choose(b));
    b.addEventListener('keydown', (e) => {
      const by = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key];
      if (!by) return;
      e.preventDefault();
      const next = all[(i + by + all.length) % all.length];
      next.focus();
      choose(next);
    });
  });
}
radios('measure-seg', (b) => { measure = b.dataset.measure; drawWrites(drive); });
radios('apps-seg', (b) => drawApps(b.dataset.measure));
radios('alert-seg', (b) => drawToast(b.dataset.alert));
for (const [id, draw] of [['r-writes', drawWrites], ['r-temp', drawTemp], ['r-free', drawFree]]) $(id).addEventListener('change', () => draw(drive));

function wireTooltip() {
  const tip = $('tip');
  let marked = null;
  const unmark = () => { marked?.setAttribute('visibility', 'hidden'); marked = null; };
  const hide = () => { tip.hidden = true; unmark(); };
  const place = (x, y) => {
    const r = tip.getBoundingClientRect();
    const left = x + 14 + r.width > innerWidth - 8 ? x - r.width - 14 : x + 14;
    const top = y + 14 + r.height > innerHeight - 8 ? y - r.height - 14 : y + 14;
    tip.style.left = `${Math.max(8, left)}px`;
    tip.style.top = `${Math.max(8, top)}px`;
  };
  const show = (t, x, y) => {
    if (tip.innerHTML !== t.dataset.tip) tip.innerHTML = t.dataset.tip;
    tip.hidden = false;
    place(x, y);
    unmark();
    if (!t.dataset.at) return;
    const [cx, cy] = t.dataset.at.split(',');
    marked = t.ownerSVGElement.querySelector('.cursor');
    marked.firstElementChild.setAttribute('x1', cx); marked.firstElementChild.setAttribute('x2', cx);
    marked.lastElementChild.setAttribute('cx', cx); marked.lastElementChild.setAttribute('cy', cy);
    marked.setAttribute('visibility', 'visible');
  };
  document.addEventListener('pointermove', (e) => {
    const t = e.target.closest?.('[data-tip]');
    if (t) show(t, e.clientX, e.clientY); else hide();
  });
  // From the keyboard, a card's or a header's explanation shows below it.
  document.addEventListener('focusin', (e) => {
    const t = e.target.closest?.('[data-tip]');
    if (!t?.matches(':focus-visible')) return;
    const r = t.getBoundingClientRect();
    show(t, r.left, r.bottom - 8);
  });
  document.addEventListener('focusout', hide);
  document.addEventListener('scroll', hide, { passive: true });
}

wireTooltip();
drawDrive(); drawRings(); drawApps('w'); drawToast('media'); drawTray(); drawStorage(); drawShutdowns(); drawSync(); drawRuns(); drawCli();

// The charts are drawn to the pixel, so a new width needs a new drawing.
const gallery = $('gallery');
let drawnAt = gallery.clientWidth, waiting;
new ResizeObserver(([entry]) => {
  if (Math.abs(entry.contentRect.width - drawnAt) < 1) return;
  clearTimeout(waiting);
  waiting = setTimeout(() => { drawnAt = entry.contentRect.width; drawDrive(); }, 150);
}).observe(gallery);
