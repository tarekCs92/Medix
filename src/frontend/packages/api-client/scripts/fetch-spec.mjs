// Downloads the OpenAPI document from a running API (default http://localhost:5080) into openapi.json.
import { writeFile } from 'node:fs/promises';

const base = process.env.MEDIX_API_URL ?? 'http://localhost:5080';
const res = await fetch(`${base}/openapi/v1.json`);
if (!res.ok) {
  throw new Error(`Failed to fetch OpenAPI document: ${res.status} ${res.statusText}`);
}
const doc = await res.json();
await writeFile(new URL('../openapi.json', import.meta.url), JSON.stringify(doc, null, 2) + '\n');
console.log('openapi.json updated from', base);
