// Static server for the preview: /three/* from node_modules/three, /files/* from out/files, / -> index.html
const http = require('http'); const fs = require('fs'); const path = require('path');
const R = path.join(__dirname, '..', '..'); const types = { '.js': 'text/javascript', '.html': 'text/html' };
http.createServer((q, s) => {
  const u = decodeURIComponent(q.url.split('?')[0]); let f;
  if (u === '/' ) f = path.join(__dirname, 'index.html'); else if (u === '/debug') f = path.join(__dirname, 'debug.html');
  else if (u.startsWith('/three/')) f = path.join(R, 'node_modules', 'three', u.slice(7));
  else if (u.startsWith('/files/')) f = path.join(R, 'out', 'files', path.basename(u));
  if (!f || !fs.existsSync(f)) { s.writeHead(404); return s.end(); }
  s.writeHead(200, { 'content-type': types[path.extname(f)] || 'application/octet-stream' }); fs.createReadStream(f).pipe(s);
}).listen(+process.env.PORT || 5099);
