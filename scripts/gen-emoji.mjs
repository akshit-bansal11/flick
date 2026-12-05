// Generates crates/features/data/{emoji,symbols}.tsv. Runs in CI only (.github/workflows/gen-data.yml).
// Node built-ins only. Every download is pinned by URL and by sha256, so a changed upstream file fails the run.
// Output columns (tab separated, one row per line, no header):
//   emoji.tsv:   codepoints  name  keywords  group  altcode(empty)  skins
//   symbols.tsv: codepoints  name  keywords  group  altcode
// codepoints are hex joined by "-" (emojibase hexcode form, FE0F kept). skins lists the skin-tone variants'
// codepoints separated by spaces; they stay out of search (plan: skin tones out of v1).
import { createHash } from "node:crypto";
import { mkdirSync, writeFileSync } from "node:fs";

const EMOJIBASE = "18.0.0";
const UNICODE = "17.0.0";
const SOURCES = {
  data: [
    `https://cdn.jsdelivr.net/npm/emojibase-data@${EMOJIBASE}/en/data.json`,
    "f8c561877ac08c3a33c96d1c02fd064b1dfbe24ddce8b6fd243ecb346ce96913",
  ],
  messages: [
    `https://cdn.jsdelivr.net/npm/emojibase-data@${EMOJIBASE}/en/messages.json`,
    "6bffab078a0d90c4cca03bd3ff1045fdba33a77d31b1408b1cf1c414d7f1ab3c",
  ],
  unicode: [
    `https://www.unicode.org/Public/${UNICODE}/ucd/UnicodeData.txt`,
    "2e1efc1dcb59c575eedf5ccae60f95229f706ee6d031835247d843c11d96470c",
  ],
  cp437: [
    "https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/PC/CP437.TXT",
    "6bad4dabcdf5940227c7d81fab130dcb18a77850b5d79de28b5dc4e047b0aaac",
  ],
  cp1252: [
    "https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/WINDOWS/CP1252.TXT",
    "f607ae328b4dff5e9bfef725f5fff0ae23f38797f8a5b95998a0d2735c0e8fad",
  ],
};

// Symbol blocks from the plan: [name, first, last]. Order here is the group order in symbols.tsv.
const BLOCKS = [
  ["general punctuation", 0x2000, 0x206f],
  ["currency symbols", 0x20a0, 0x20cf],
  ["letterlike symbols", 0x2100, 0x214f],
  ["number forms", 0x2150, 0x218f],
  ["arrows", 0x2190, 0x21ff],
  ["mathematical operators", 0x2200, 0x22ff],
  ["miscellaneous technical", 0x2300, 0x23ff],
  ["box drawing", 0x2500, 0x257f],
  ["block elements", 0x2580, 0x259f],
  ["geometric shapes", 0x25a0, 0x25ff],
  ["miscellaneous symbols", 0x2600, 0x26ff],
  ["dingbats", 0x2700, 0x27bf],
  ["supplemental arrows-a", 0x27f0, 0x27ff],
  ["supplemental arrows-b", 0x2900, 0x297f],
  ["supplemental mathematical operators", 0x2a00, 0x2aff],
];
const ALT_GROUP = "alt code characters";
const PRINTABLE = /^[\p{L}\p{M}\p{N}\p{P}\p{S}]$/u; // no controls, spaces or format characters

async function get(key) {
  const [url, sha] = SOURCES[key];
  const res = await fetch(url);
  if (!res.ok) throw new Error(`${url}: HTTP ${res.status}`);
  const buf = Buffer.from(await res.arrayBuffer());
  const got = createHash("sha256").update(buf).digest("hex");
  if (got !== sha) throw new Error(`${url}: sha256 ${got} != pinned ${sha}`);
  return buf.toString("utf8");
}

const clean = (s) => s.replace(/[\t\r\n]+/g, " ").trim();
const cmp = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const hex = (cp) => cp.toString(16).toUpperCase().padStart(4, "0");

// "0xNN<TAB>0xUUUU<TAB>#NAME" lines of a Microsoft code page mapping; undefined bytes have no code point.
function parseMapping(text) {
  const map = new Map();
  for (const line of text.split("\n")) {
    const m = /^0x([0-9A-Fa-f]{2})\s+0x([0-9A-Fa-f]{4})/.exec(line);
    if (m) map.set(Number.parseInt(m[1], 16), Number.parseInt(m[2], 16));
  }
  return map;
}

const [data, messages, unicodeText, cp437Text, cp1252Text] = await Promise.all(
  ["data", "messages", "unicode", "cp437", "cp1252"].map(get),
);

// Emoji. Entries without a group (regional indicators) and the skin-tone component group are not emoji to pick.
const groups = JSON.parse(messages).groups;
const groupName = new Map(groups.map((g) => [g.order, g.message]));
const componentGroup = groups.find((g) => g.key === "component").order;
const emojiRows = [];
const emojiSingles = new Set(); // single code points that are emoji, to drop duplicate symbol rows
for (const e of JSON.parse(data)) {
  if (e.group === undefined || e.group === componentGroup) continue;
  const cps = e.hexcode.split("-");
  const base = cps.filter((c) => c !== "FE0F");
  if (base.length === 1) emojiSingles.add(Number.parseInt(base[0], 16));
  emojiRows.push({
    order: e.group,
    name: clean(e.label.toLowerCase()),
    line: [
      e.hexcode,
      clean(e.label.toLowerCase()),
      clean((e.tags ?? []).join(" ").toLowerCase()),
      groupName.get(e.group),
      "",
      (e.skins ?? []).map((s) => s.hexcode).join(" "),
    ].join("\t"),
  });
}
emojiRows.sort((a, b) => a.order - b.order || cmp(a.name, b.name) || cmp(a.line, b.line));

// Alt codes: CP437 Alt+1..255 (typed as is) and Windows-1252 Alt+0128..0255 (typed with a leading 0).
// Printable results only. ASCII letters and digits are not worth a row.
const alt = new Map(); // code point -> ["Alt+169", "Alt+0169"]
const addAlt = (cp, label) => {
  if (cp === undefined) return;
  const ch = String.fromCodePoint(cp);
  if (!PRINTABLE.test(ch) || (cp < 128 && /[A-Za-z0-9]/.test(ch))) return;
  alt.set(cp, [...(alt.get(cp) ?? []), label]);
};
for (const [byte, cp] of [...parseMapping(cp437Text)].sort((a, b) => a[0] - b[0])) {
  if (byte >= 1) addAlt(cp, `Alt+${byte}`);
}
for (const [byte, cp] of [...parseMapping(cp1252Text)].sort((a, b) => a[0] - b[0])) {
  if (byte >= 128) addAlt(cp, `Alt+${String(byte).padStart(4, "0")}`);
}

// Symbols: assigned characters in the listed blocks plus every alt-code character.
const names = new Map(); // code point -> lower-cased name (UnicodeData range markers and controls skipped)
for (const line of unicodeText.split("\n")) {
  const f = line.split(";");
  if (f.length < 3 || f[1].startsWith("<")) continue;
  names.set(Number.parseInt(f[0], 16), f[1].toLowerCase());
}
const symbolRows = [];
const addSymbol = (cp, groupIdx, group) => {
  const name = names.get(cp);
  const ch = String.fromCodePoint(cp);
  if (!name || !PRINTABLE.test(ch)) return;
  const altcode = (alt.get(cp) ?? []).join(" ");
  if (!altcode && emojiSingles.has(cp)) return; // already an emoji row
  symbolRows.push({ groupIdx, name, cp, line: [hex(cp), name, "", group, altcode].join("\t") });
};
BLOCKS.forEach(([group, lo, hi], i) => {
  for (let cp = lo; cp <= hi; cp++) addSymbol(cp, i, group);
});
const inBlocks = (cp) => BLOCKS.some(([, lo, hi]) => cp >= lo && cp <= hi);
for (const cp of alt.keys()) {
  if (!inBlocks(cp)) addSymbol(cp, BLOCKS.length, ALT_GROUP);
}
symbolRows.sort((a, b) => a.groupIdx - b.groupIdx || cmp(a.name, b.name) || a.cp - b.cp);

// Sanity floor: a parse that silently drops most of a source must fail the run.
if (emojiRows.length < 1500) throw new Error(`only ${emojiRows.length} emoji rows`);
if (symbolRows.length < 1500) throw new Error(`only ${symbolRows.length} symbol rows`);
if (!symbolRows.some((r) => r.line.startsWith("00A9\t") && r.line.includes("Alt+0169"))) {
  throw new Error("copyright sign lost its Alt+0169 code");
}

const out = "crates/features/data";
mkdirSync(out, { recursive: true });
writeFileSync(`${out}/emoji.tsv`, `${emojiRows.map((r) => r.line).join("\n")}\n`);
writeFileSync(`${out}/symbols.tsv`, `${symbolRows.map((r) => r.line).join("\n")}\n`);
console.log(`emoji.tsv: ${emojiRows.length} rows (emojibase-data ${EMOJIBASE})`);
console.log(
  `symbols.tsv: ${symbolRows.length} rows (Unicode ${UNICODE}, ${alt.size} alt-code characters)`,
);
