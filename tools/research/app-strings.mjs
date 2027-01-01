#!/usr/bin/env node
// Decode obfuscated string literals from a decrypted copy of the vendor app.js.
//
// The vendor bundle keeps its strings in a rotated array behind a decoder (obfuscator.io style).
// This script evaluates only the array + decoder functions from the bundle and resolves indices
// like `alias(0x113d)` -> "sendReport".
//
// Usage:
//   node tools/research/app-strings.mjs <decrypted-app.js> [0x113d 0x14ea ...]
//
// The decrypted bundle is vendor code and is not part of this repository; keep it under research/.

import fs from 'node:fs';
import vm from 'node:vm';

const [, , bundlePath, ...indices] = process.argv;
if (!bundlePath) {
  console.error('usage: node app-strings.mjs <decrypted-app.js> [hex-index ...]');
  process.exit(2);
}

const src = fs.readFileSync(bundlePath, 'utf8');

function extractFunction(source, name) {
  const start = source.indexOf(`function ${name}(`);
  if (start < 0) throw new Error(`function ${name} not found`);
  let depth = 0;
  for (let i = source.indexOf('{', start); i < source.length; i++) {
    const ch = source[i];
    if (ch === '{') depth++;
    else if (ch === '}') {
      depth--;
      if (depth === 0) return source.substring(start, i + 1);
    } else if (ch === '"' || ch === "'" || ch === '`') {
      const q = ch;
      for (i++; i < source.length && source[i] !== q; i++) if (source[i] === '\\') i++;
    }
  }
  throw new Error(`unterminated function ${name}`);
}

// The decoder lives in the preamble, before the first real declaration, plus two hoisted
// function declarations that appear later in the file.
const preambleEnd = src.indexOf('var hte=');
if (preambleEnd < 0) throw new Error('unexpected bundle layout (preamble marker not found)');
const prefix = [src.substring(0, preambleEnd), extractFunction(src, 'a'), extractFunction(src, 'b'), 'this.__b = b;'].join('\n');

const ctx = {};
vm.createContext(ctx);
vm.runInContext(prefix, ctx, { timeout: 5000 });

if (indices.length === 0) {
  console.error('decoder loaded; pass string indices to resolve');
  process.exit(0);
}

for (const raw of indices) {
  const n = raw.startsWith('0x') ? parseInt(raw, 16) : parseInt(raw, 10);
  let value;
  try {
    value = ctx.__b(n);
  } catch (err) {
    value = `<error: ${err.message}>`;
  }
  console.log(`${raw} => ${JSON.stringify(value)}`);
}
