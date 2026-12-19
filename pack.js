const fs = require('fs');
const path = require('path');

const OUT_DIR = __dirname;
const MASTER_PATH = path.join(OUT_DIR, 'en_master.json');
const TABLES_DIR = path.join(OUT_DIR, 'tables');
const DIST_DIR = path.join(OUT_DIR, 'dist');
const DIST_PATH = path.join(DIST_DIR, 'tr_strings.json');
const FALLBACK_PATH = path.join(DIST_DIR, 'tr_fallback.json');
const FALLBACK_PATTERNS_PATH = path.join(DIST_DIR, 'tr_fallback_patterns.json');

// Fallback keys are matched against raw TMP_Text values, so keep only
// reasonably long, multi-word strings. Very short UI labels are too ambiguous.
const FALLBACK_MIN_LENGTH = 12;
const FALLBACK_MIN_WORDS = 2;

// Pattern fallbacks replace runtime variables with captures. Keep templates
// specific enough that short labels cannot accidentally match arbitrary text.
const PATTERN_MIN_LITERAL_LENGTH = 18;
const PATTERN_MIN_LITERAL_WORDS = 3;
const SIMPLE_PLACEHOLDER_RE = /^(?:[A-Za-z_][A-Za-z0-9_]*|\d+)$/;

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
const fallbackCandidates = new Map();
const fallbackPatternCandidates = new Map();
let totalRows = 0;
let translatedRows = 0;

function addFallbackCandidate(en, tr) {
  if (typeof en !== 'string' || typeof tr !== 'string') return;

  const enTrimmed = en.trim();
  const trTrimmed = tr.trim();
  if (enTrimmed === '' || trTrimmed === '') return;
  if (enTrimmed === trTrimmed) return;
  if (enTrimmed.length < FALLBACK_MIN_LENGTH) return;
  if (enTrimmed.split(/\s+/).length < FALLBACK_MIN_WORDS) return;

  if (!fallbackCandidates.has(en)) fallbackCandidates.set(en, new Set());
  fallbackCandidates.get(en).add(tr);
}

function parseSimpleTemplate(str) {
  const parts = [];
  const placeholders = [];
  const re = /\{([^{}]*)\}/g;
  let last = 0;
  let match;

  while ((match = re.exec(str)) !== null) {
    const name = match[1];
    if (!SIMPLE_PLACEHOLDER_RE.test(name)) return null;
    parts.push(str.slice(last, match.index));
    placeholders.push(name);
    last = re.lastIndex;
  }

  if (placeholders.length === 0) return null;
  parts.push(str.slice(last));

  // Reject malformed/stray braces and skip ambiguous repeated placeholders.
  for (const part of parts) {
    if (part.includes('{') || part.includes('}')) return null;
  }
  if (new Set(placeholders).size !== placeholders.length) return null;

  return { parts, placeholders };
}

function buildRegexFromTemplate(parts, placeholderCount) {
  const escapeLiteral = (s) => s
    .replace(/[\\^$.*+?()[\]{}|]/g, '\\$&')
    .replace(/\n/g, '\\n')
    .replace(/\r/g, '\\r')
    .replace(/\t/g, '\\t');

  let regex = '^';
  for (let i = 0; i < parts.length; i++) {
    regex += escapeLiteral(parts[i]);
    if (i < placeholderCount) regex += '(.+?)';
  }
  return regex + '$';
}

function addFallbackPatternCandidate(en, tr) {
  if (typeof en !== 'string' || typeof tr !== 'string') return;

  const enTrimmed = en.trim();
  const trTrimmed = tr.trim();
  if (enTrimmed === '' || trTrimmed === '') return;
  if (enTrimmed === trTrimmed) return;
  if (!enTrimmed.includes('{')) return;

  const parsedEn = parseSimpleTemplate(en);
  if (!parsedEn) return;

  const parsedTr = parseSimpleTemplate(tr);
  if (!parsedTr) return;

  const enPlaceholders = [...parsedEn.placeholders].sort();
  const trPlaceholders = [...parsedTr.placeholders].sort();
  if (enPlaceholders.length !== trPlaceholders.length) return;
  for (let i = 0; i < enPlaceholders.length; i++) {
    if (enPlaceholders[i] !== trPlaceholders[i]) return;
  }

  // Avoid ambiguous patterns where placeholders are directly adjacent.
  for (let i = 1; i < parsedEn.parts.length - 1; i++) {
    if (parsedEn.parts[i].length === 0) return;
  }

  const literal = parsedEn.parts.join('').trim();
  if (literal.length < PATTERN_MIN_LITERAL_LENGTH) return;
  const literalWords = literal.split(/\s+/).filter(Boolean);
  if (literalWords.length < PATTERN_MIN_LITERAL_WORDS) return;

  if (!fallbackPatternCandidates.has(en)) {
    fallbackPatternCandidates.set(en, {
      parsedEn,
      translations: new Set(),
    });
  }
  fallbackPatternCandidates.get(en).translations.add(tr);
}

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
    addFallbackCandidate(mRow.en, row.tr);
    addFallbackPatternCandidate(mRow.en, row.tr);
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

const fallback = {};
let fallbackConflicts = 0;
const sortedFallbackKeys = [...fallbackCandidates.keys()].sort();
for (const en of sortedFallbackKeys) {
  const translations = fallbackCandidates.get(en);
  if (translations.size !== 1) {
    // Same English text maps to different Turkish strings in different contexts.
    fallbackConflicts++;
    continue;
  }
  fallback[en] = [...translations][0];
}
fs.writeFileSync(FALLBACK_PATH, JSON.stringify(fallback, null, 2), 'utf8');

const fallbackPatterns = [];
let fallbackPatternConflicts = 0;
const sortedPatternKeys = [...fallbackPatternCandidates.keys()].sort();
for (const en of sortedPatternKeys) {
  const candidate = fallbackPatternCandidates.get(en);
  if (candidate.translations.size !== 1) {
    fallbackPatternConflicts++;
    continue;
  }

  const tr = [...candidate.translations][0];
  fallbackPatterns.push({
    en,
    tr,
    regex: buildRegexFromTemplate(candidate.parsedEn.parts, candidate.parsedEn.placeholders.length),
    placeholders: candidate.parsedEn.placeholders,
  });
}
fs.writeFileSync(FALLBACK_PATTERNS_PATH, JSON.stringify(fallbackPatterns, null, 2), 'utf8');

console.log(JSON.stringify({
  status: 'OK',
  tableFiles: files.length,
  totalRows,
  translatedRows,
  errors: 0,
  output: DIST_PATH,
  fallbackEntries: Object.keys(fallback).length,
  fallbackConflicts,
  fallbackOutput: FALLBACK_PATH,
  fallbackPatternEntries: fallbackPatterns.length,
  fallbackPatternConflicts,
  fallbackPatternsOutput: FALLBACK_PATTERNS_PATH,
}, null, 2));
