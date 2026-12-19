const fs = require('fs');
const path = require('path');

const WORKSPACE = path.resolve(__dirname, '..');
const OUT_DIR = __dirname;
const TABLES_DIR = path.join(OUT_DIR, 'tables');
const BUNDLE_DIR = path.join(
  WORKSPACE,
  'Schedule I_Data',
  'StreamingAssets',
  'aa',
  'StandaloneWindows64'
);

// --- Reuse UnityFS / SerializedFile helpers from existing inspect_unity.js ---
function findInspectHelper() {
  const candidates = [
    path.join(__dirname, 'inspect_unity.js'),
    process.env.INSPECT_UNITY_JS,
  ].filter(Boolean);
  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  throw new Error('Could not locate inspect_unity.js helper (place it next to extract.js or set INSPECT_UNITY_JS)');
}

const inspectSrc = fs.readFileSync(findInspectHelper(), 'utf8');
const helpersSrc = inspectSrc
  .split('const bundleDir =')[0]
  .replace('class Reader {', 'var Reader = class {');
eval(helpersSrc);

// --- Parse SharedTableData (including optional Comment metadata via SerializeReference) ---
function parseSharedTableData(sf, obj) {
  const h = parseMonoBehaviourHeader(sf, obj);
  const r = new Reader(h.data, sf.le);
  r.pos = h.restPos;
  const collection = r.str();
  const collectionGuid = r.str();
  const entryCount = r.i32();
  const entries = [];
  for (let i = 0; i < entryCount; i++) {
    const id = r.i64();
    const key = r.str();
    const mc = r.i32();
    const metaRids = [];
    for (let j = 0; j < mc; j++) {
      metaRids.push(r.i64().toString());
    }
    entries.push({ id: id.toString(), key, metaRids });
  }
  // Table-level m_Metadata.m_Items
  const tblMetaCnt = r.i32();
  for (let i = 0; i < tblMetaCnt; i++) r.i64();
  // m_KeyGenerator rid
  if (r.pos + 8 <= h.data.length) r.i64();

  // Parse ManagedReferencesRegistry (version=2) for Comment metadata
  const commentsByRid = new Map();
  if (r.pos + 8 <= h.data.length) {
    const refVer = r.i32();
    if (refVer === 2) {
      const refCount = r.i32();
      // Walk forward conservatively: extract any Comment ref blocks by parsing known types
      const knownTypes = new Map([
        ['DistributedUIDGenerator', () => { r.bytes(8); }],
        ['Comment', (rid) => {
          const text = r.str();
          if (text) commentsByRid.set(rid, text);
        }],
      ]);
      for (let i = 0; i < refCount && r.pos + 16 <= h.data.length; i++) {
        const rid = r.i64().toString();
        const cls = r.str();
        const ns = r.str();
        const asm = r.str();
        const fn = knownTypes.get(cls);
        if (fn) {
          fn(rid);
        } else {
          // Unknown SerializeReference type (e.g. PhraseMetadata) — check if any remaining ref is Comment
          const rest = h.data.subarray(r.pos);
          if (rest.includes(Buffer.from('Comment\0'))) {
            // Find exact Comment entry pattern: "Comment" str + "UnityEngine.Localization.Metadata" str + "Unity.Localization" str + comment str
            const needle = Buffer.from('\x07\x00\x00\x00Comment\x00');
            let idx = 0;
            while ((idx = rest.indexOf(needle, idx)) !== -1) {
              if (idx >= 8) {
                const cRid = rest.readBigInt64LE(idx - 8).toString();
                const cr = new Reader(rest, sf.le);
                cr.pos = idx;
                cr.str(); // Comment
                cr.str(); // ns
                cr.str(); // asm
                const text = cr.str();
                if (text) commentsByRid.set(cRid, text);
              }
              idx += needle.length;
            }
          }
          break;
        }
      }
    }
  }

  for (const e of entries) {
    for (const rid of e.metaRids) {
      if (commentsByRid.has(rid)) {
        e.comment = commentsByRid.get(rid);
        break;
      }
    }
    delete e.metaRids;
  }

  return { collection, collectionGuid, entries };
}

function parseFullStringTable(sf, obj) {
  const h = parseMonoBehaviourHeader(sf, obj);
  const r = new Reader(h.data, sf.le);
  r.pos = h.restPos;
  const localeCode = r.str();
  const sharedFileID = r.i32();
  const sharedPathID = r.i64();
  const metaCnt = r.i32();
  if (metaCnt !== 0) {
    throw new Error(`Unexpected table metadata count ${metaCnt} in ${h.name}`);
  }
  const tableCount = r.i32();
  const entries = [];
  for (let i = 0; i < tableCount; i++) {
    const id = r.i64();
    const localized = r.str();
    const eMetaCnt = r.i32();
    if (eMetaCnt !== 0) {
      throw new Error(`Unexpected entry metadata count ${eMetaCnt} in ${h.name}`);
    }
    entries.push({ id: id.toString(), localized });
  }
  return { name: h.name, localeCode, sharedPathID: sharedPathID.toString(), entries };
}

// --- Tag & SmartFormat analysis ---
function extractTags(str) {
  const tags = [];
  // Rich-text tags like <b>, </b>, <h1>, </h>, <color=#fff>, <size=12>, <sprite=0>, etc.
  const rtRe = /<\/?[a-zA-Z][a-zA-Z0-9_-]*(?:=[^<>]*)?\/?>/g;
  let m;
  while ((m = rtRe.exec(str)) !== null) {
    tags.push(m[0]);
  }
  // Balanced {...} SmartFormat placeholders (handles nested braces)
  let depth = 0;
  let start = -1;
  for (let i = 0; i < str.length; i++) {
    if (str[i] === '{') {
      if (depth === 0) start = i;
      depth++;
    } else if (str[i] === '}') {
      depth--;
      if (depth === 0 && start !== -1) {
        tags.push(str.slice(start, i + 1));
        start = -1;
      } else if (depth < 0) {
        depth = 0;
      }
    }
  }
  return tags;
}

function findMalformedTags(str) {
  const issues = [];
  // Unbalanced curly braces
  let braceDepth = 0;
  for (const ch of str) {
    if (ch === '{') braceDepth++;
    else if (ch === '}') {
      braceDepth--;
      if (braceDepth < 0) {
        issues.push('unmatched }');
        break;
      }
    }
  }
  if (braceDepth > 0) issues.push('unclosed {');

  // Rich-text open/close check (excluding self-closing like <br> or <sprite=...>)
  const stack = [];
  const rtRe = /<(\/?)([a-zA-Z][a-zA-Z0-9_-]*)(?:=[^<>]*)?(\/?)>/g;
  const voidTags = new Set(['br', 'sprite', 'space', 'pos', 'voffset', 'indent', 'line-indent', 'page', 'cspace', 'mspace', 'mark']);
  let m;
  while ((m = rtRe.exec(str)) !== null) {
    const [, closing, rawName, selfClose] = m;
    const tag = rawName.toLowerCase();
    if (selfClose || voidTags.has(tag)) continue;
    if (!closing) {
      stack.push(tag);
    } else {
      const idx = stack.lastIndexOf(tag);
      if (idx === -1) {
        issues.push(`unexpected </${rawName}> (open: [${stack.join(',')}])`);
      } else {
        if (idx !== stack.length - 1) {
          issues.push(`mismatched </${rawName}> over <${stack[stack.length - 1]}>`);
        }
        stack.splice(idx, 1);
      }
    }
  }
  for (const unclosed of stack) {
    issues.push(`unclosed <${unclosed}>`);
  }
  return issues;
}

function isComplexSmartFormat(str) {
  return /\{[^}]*\b(?:plural|choose|cond)\s*:/i.test(str);
}

// --- Main ---
fs.mkdirSync(TABLES_DIR, { recursive: true });

// 1. Load SharedTableData
const sharedBundle = parseBundle(path.join(BUNDLE_DIR, 'localization-assets-shared_assets_all.bundle'));
const sharedSF = parseSerializedFile(sharedBundle.files[0].data);
const sharedByCollection = new Map();
const sharedEntryMapByColl = new Map(); // coll -> Map(id -> {key, comment})

for (const obj of sharedSF.objects.filter(o => o.type.classID === 114)) {
  const sd = parseSharedTableData(sharedSF, obj);
  sharedByCollection.set(sd.collection, sd);
  const emap = new Map();
  for (const e of sd.entries) {
    emap.set(e.id, { key: e.key, comment: e.comment });
  }
  sharedEntryMapByColl.set(sd.collection, emap);
}

// 2. Load both English StringTable bundles
const enSources = [
  { label: 'main', file: 'localization-string-tables-english(en)_assets_all.bundle' },
  { label: 'secondary', file: 'localization-string-tables-english_assets_all.bundle' },
];

const master = [];
const tablesByCollection = new Map();
const dupTableNames = [];
const dupIdsWithinTable = [];
const orphanIds = [];
const malformedTagEntries = [];
const complexSmartFmtEntries = [];
const seenCollections = new Set();
let totalTables = 0;

for (const src of enSources) {
  const b = parseBundle(path.join(BUNDLE_DIR, src.file));
  const sf = parseSerializedFile(b.files[0].data);
  const mbs = sf.objects.filter(o => o.type.classID === 114);
  for (const obj of mbs) {
    const tbl = parseFullStringTable(sf, obj);
    const collection = tbl.name.replace(/_en$/, '');
    if (seenCollections.has(collection)) {
      dupTableNames.push({ collection, bundle: src.label });
    }
    seenCollections.add(collection);
    totalTables++;

    const sharedMap = sharedEntryMapByColl.get(collection);
    if (!sharedMap) {
      throw new Error(`Missing SharedTableData for collection "${collection}"`);
    }

    const seenIds = new Set();
    const tableRows = [];

    for (const e of tbl.entries) {
      if (seenIds.has(e.id)) {
        dupIdsWithinTable.push({ collection, id: e.id });
      }
      seenIds.add(e.id);

      const sEntry = sharedMap.get(e.id);
      if (!sEntry) {
        orphanIds.push({ collection, id: e.id, en: e.localized });
      }
      const key = sEntry ? sEntry.key : '';
      const comment = sEntry && sEntry.comment ? sEntry.comment : undefined;

      const masterRow = {
        collection,
        id: e.id,
        key,
        en: e.localized,
        bundle: src.label,
      };
      if (comment !== undefined) masterRow.comment = comment;
      master.push(masterRow);

      const tags = extractTags(e.localized);
      const row = {
        id: e.id,
        key,
        en: e.localized,
        tr: '',
      };
      if (tags.length > 0) row.tags = tags;
      tableRows.push(row);

      const bad = findMalformedTags(e.localized);
      if (bad.length > 0) {
        malformedTagEntries.push({ collection, id: e.id, key, issues: bad, en: e.localized });
      }
      if (isComplexSmartFormat(e.localized)) {
        complexSmartFmtEntries.push({ collection, id: e.id, key, en: e.localized });
      }
    }

    tablesByCollection.set(collection, tableRows);
  }
}

// Check for SharedTableData IDs missing from English StringTables
const enIdsByColl = new Map();
for (const row of master) {
  if (!enIdsByColl.has(row.collection)) enIdsByColl.set(row.collection, new Set());
  enIdsByColl.get(row.collection).add(row.id);
}
const sharedOnlyOrphans = [];
for (const [coll, sd] of sharedByCollection) {
  const enSet = enIdsByColl.get(coll) || new Set();
  for (const e of sd.entries) {
    if (!enSet.has(e.id)) {
      sharedOnlyOrphans.push({ collection: coll, id: e.id, key: e.key });
    }
  }
}

// Sort deterministically
master.sort((a, b) => a.collection.localeCompare(b.collection) || a.id.localeCompare(b.id));

// Write en_master.json
fs.writeFileSync(path.join(OUT_DIR, 'en_master.json'), JSON.stringify(master, null, 2), 'utf8');

// Write per-collection tables/<collection>.json
for (const [collection, rows] of [...tablesByCollection.entries()].sort((a, b) => a[0].localeCompare(b[0]))) {
  fs.writeFileSync(path.join(TABLES_DIR, `${collection}.json`), JSON.stringify(rows, null, 2), 'utf8');
}

// Also count global duplicate keys/comments stats
const commentsCount = master.filter(r => r.comment !== undefined).length;
const dupKeyMap = new Map();
for (const r of master) {
  const k = `${r.collection}::${r.key}`;
  dupKeyMap.set(k, (dupKeyMap.get(k) || 0) + 1);
}
const dupKeysWithinTable = [...dupKeyMap.entries()].filter(([, c]) => c > 1);

console.log(JSON.stringify({
  tables: totalTables,
  sharedTables: sharedByCollection.size,
  entries: master.length,
  commentsFound: commentsCount,
  duplicateTables: dupTableNames.length,
  duplicateIdsWithinTable: dupIdsWithinTable.length,
  duplicateKeysWithinTable: dupKeysWithinTable.length,
  orphanIdsInEnglish: orphanIds.length,
  orphanIdsInSharedOnly: sharedOnlyOrphans.length,
  malformedTags: malformedTagEntries.length,
  complexSmartFormat: complexSmartFmtEntries.length,
  sampleMalformed: malformedTagEntries.slice(0, 5),
  sampleComplexSmartFormat: complexSmartFmtEntries.slice(0, 5),
  sampleIds: master.slice(0, 3).map(x => ({ collection: x.collection, id: x.id, key: x.key })),
}, null, 2));
