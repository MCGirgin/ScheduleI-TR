const fs = require('fs');
const path = require('path');

const OUT_DIR = __dirname;
const MASTER_PATH = path.join(OUT_DIR, 'en_master.json');
const TABLES_DIR = path.join(OUT_DIR, 'tables');
const DIST_DIR = path.join(OUT_DIR, 'dist');
const DIST_PATH = path.join(DIST_DIR, 'tr_strings.json');

function extractRichTags(str) {
  const out = [];
  const rtRe = /<\/?[a-zA-Z][a-zA-Z0-9_-]*(?:=[^<>]*)?\/?>/g;
  let m;
  while ((m = rtRe.exec(str)) !== null) out.push(m[0]);
  return out;
}

function extractPlaceholders(str) {
  const out = [];
  let depth = 0;
  let start = -1;
  for (let i = 0; i < str.length; i++) {
    if (str[i] === '{') {
      if (depth === 0) start = i;
      depth++;
    } else if (str[i] === '}') {
      depth--;
      if (depth === 0 && start !== -1) {
        out.push(str.slice(start, i + 1));
        start = -1;
      } else if (depth < 0) {
        depth = 0;
      }
    }
  }
  return out;
}

function multisetDiff(expected, actual) {
  const counts = new Map();
  for (const item of expected) counts.set(item, (counts.get(item) || 0) + 1);
  for (const item of actual) counts.set(item, (counts.get(item) || 0) - 1);
  const missing = [];
  const extra = [];
  for (const [k, v] of counts) {
    if (v > 0) missing.push(`${k} (x${v})`);
    else if (v < 0) extra.push(`${k} (x${-v})`);
  }
  return { missing, extra };
}

// Validate en_master.json exists
if (!fs.existsSync(MASTER_PATH)) {
  console.error('Missing en_master.json. Run extract.js first.');
  process.exit(1);
}
const master = JSON.parse(fs.readFileSync(MASTER_PATH, 'utf8'));
const masterByColl = new Map();
for (const row of master) {
  if (!masterByColl.has(row.collection)) masterByColl.set(row.collection, new Map());
  masterByColl.get(row.collection).set(String(row.id), row);
}

const files = fs.readdirSync(TABLES_DIR).filter(f => f.endsWith('.json')).sort();
const errors = [];
const out = {};
let totalRows = 0;
let translatedRows = 0;

for (const file of files) {
  const collection = file.slice(0, -5);
  const fullPath = path.join(TABLES_DIR, file);
  let rows;
  try {
    const raw = fs.readFileSync(fullPath, 'utf8');
    if (raw.includes('\uFFFD')) {
      errors.push(`${file}: invalid UTF-8 replacement char (U+FFFD) detected`);
    }
    rows = JSON.parse(raw);
  } catch (e) {
    errors.push(`${file}: invalid JSON/UTF-8 (${e.message})`);
    continue;
  }

  if (!Array.isArray(rows)) {
    errors.push(`${file}: root must be a JSON array`);
    continue;
  }

  const expectedMap = masterByColl.get(collection);
  if (!expectedMap) {
    errors.push(`${file}: unknown collection "${collection}" (not in en_master.json)`);
    continue;
  }

  const seenIds = new Set();
  for (let i = 0; i < rows.length; i++) {
    const row = rows[i];
    totalRows++;
    if (typeof row.id !== 'string' || !/^\d+$/.test(row.id)) {
      errors.push(`${file}[${i}]: id must be a decimal string, got ${JSON.stringify(row.id)}`);
      continue;
    }
    if (seenIds.has(row.id)) {
      errors.push(`${file}[${i}]: duplicate id "${row.id}"`);
      continue;
    }
    seenIds.add(row.id);

    const mRow = expectedMap.get(row.id);
    if (!mRow) {
      errors.push(`${file}[${i}]: id "${row.id}" not found in en_master.json`);
      continue;
    }

    if (typeof row.tr !== 'string') {
      errors.push(`${file}[${i}] (${row.id}): tr must be a string`);
      continue;
    }

    if (row.tr.trim() === '') continue;

    // Validate preserved {...} SmartFormat placeholders and rich-text tags
    const phDiff = multisetDiff(extractPlaceholders(mRow.en), extractPlaceholders(row.tr));
    if (phDiff.missing.length || phDiff.extra.length) {
      errors.push(
        `${file} (${row.id}): placeholder mismatch | missing=[${phDiff.missing.join(', ')}] extra=[${phDiff.extra.join(', ')}]`
      );
    }
    const rtDiff = multisetDiff(extractRichTags(mRow.en), extractRichTags(row.tr));
    if (rtDiff.missing.length || rtDiff.extra.length) {
      errors.push(
        `${file} (${row.id}): rich-text tag mismatch | missing=[${rtDiff.missing.join(', ')}] extra=[${rtDiff.extra.join(', ')}]`
      );
    }

    if (!out[collection]) out[collection] = {};
    out[collection][row.id] = row.tr;
    translatedRows++;
  }

  for (const id of expectedMap.keys()) {
    if (!seenIds.has(id)) {
      errors.push(`${file}: missing expected id "${id}"`);
    }
  }
}

for (const coll of masterByColl.keys()) {
  if (!files.includes(`${coll}.json`)) {
    errors.push(`Missing table file: tables/${coll}.json`);
  }
}

if (errors.length > 0) {
  console.error(`Validation FAILED with ${errors.length} error(s):`);
  for (const err of errors.slice(0, 50)) console.error('  - ' + err);
  if (errors.length > 50) console.error(`  ... and ${errors.length - 50} more`);
  process.exit(1);
}

fs.mkdirSync(DIST_DIR, { recursive: true });
fs.writeFileSync(DIST_PATH, JSON.stringify(out, null, 2), 'utf8');

console.log(JSON.stringify({
  status: 'OK',
  tableFiles: files.length,
  totalRows,
  translatedRows,
  errors: 0,
  output: DIST_PATH,
}, null, 2));
