const o = require('../../contracts/openapi-v1.json');
const want = process.argv.slice(2);
function show(s, depth=0) {
  if (!s) return '?';
  if (s.$ref) { const n = s.$ref.split('/').pop(); return depth > 1 ? n : n + show(o.components.schemas[n], depth+1); }
  if (s.type === 'array' || (Array.isArray(s.type) && s.type.includes('array'))) return '[' + show(s.items, depth) + ']';
  if (s.properties) return '{' + Object.entries(s.properties).map(([k,v]) => k + ':' + (v.$ref ? show(v, depth+1) : (v.enum ? v.enum.join('|') : (Array.isArray(v.type)?v.type.join('/'):v.type) || (v.oneOf||v.anyOf ? 'x' : '?')))).join(', ') + '}';
  return s.type || JSON.stringify(s).slice(0,80);
}
for (const [p, ops] of Object.entries(o.paths)) {
  if (want.length && !want.some(w => p.includes(w))) continue;
  for (const [m, op] of Object.entries(ops)) {
    if (m === 'get' || m === 'delete') continue;
    const b = op.requestBody?.content?.['application/json']?.schema;
    console.log(m.toUpperCase(), p, b ? show(b) : '(no body)');
  }
}
