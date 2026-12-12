const sharp = require('sharp'); const fs = require('fs'); const path = require('path');
const [dir, out, start, count] = [process.argv[2], process.argv[3], +process.argv[4], +process.argv[5]];
(async () => {
  const files = fs.readdirSync(dir).filter(f => f.endsWith('.png')).sort().slice(start, start + count);
  const W = 680, cols = 3; const tiles = [];
  for (const f of files) {
    const img = await sharp(path.join(dir, f)).resize({ width: W, height: 450, fit: 'contain', background: '#fff' }).png().toBuffer();
    const label = Buffer.from(`<svg width="${W}" height="28"><rect width="100%" height="100%" fill="#000"/><text x="6" y="20" font-size="18" fill="#fff" font-family="Arial">${f}</text></svg>`);
    tiles.push(await sharp({ create: { width: W, height: 478, channels: 3, background: '#fff' } }).composite([{ input: label, top: 0, left: 0 }, { input: img, top: 28, left: 0 }]).png().toBuffer());
  }
  const rows = Math.ceil(tiles.length / cols);
  await sharp({ create: { width: W * cols, height: 478 * rows, channels: 3, background: '#888' } })
    .composite(tiles.map((t, i) => ({ input: t, left: (i % cols) * W, top: Math.floor(i / cols) * 478 }))).png().toFile(out);
  console.log(files.join(' '));
})();
