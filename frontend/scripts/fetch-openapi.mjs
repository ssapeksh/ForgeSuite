// Saves the API's OpenAPI document as openapi.json: the committed contract snapshot (ISSUE-041). The web client's types
// are generated from this file (npm run gen:types), a backend test fails when the API no longer matches it, and CI fails
// when schema.d.ts no longer matches it. Usage: node --use-system-ca scripts/fetch-openapi.mjs [url]
import { writeFile } from 'node:fs/promises';

const url = process.argv[2] ?? 'https://localhost:7181/openapi/v1.json';
const response = await fetch(url);
if (!response.ok) throw new Error(`${url} answered ${String(response.status)}`);

const document = await response.json();
delete document.servers; // where it happened to be served from isn't part of the contract

await writeFile(new URL('../openapi.json', import.meta.url), `${JSON.stringify(document, null, 2)}\n`);
console.log(`Saved openapi.json from ${url}`);
