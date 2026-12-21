const fs = require('node:fs');
const path = require('node:path');
const sidebar = require('./sidebars').docs;

// Keep the machine-readable index in the same order as the human guide.
module.exports = function markdownIndex() {
  return {
    name: 'atlasnet-markdown-index',
    async postBuild({outDir, siteConfig}) {
      const base = new URL('markdown/', siteConfig.url + siteConfig.baseUrl);
      const index = ['# AtlasNet Unity', '', '> Unity networking, shared worlds and shard deployment.', ''];
      function visit(item) {
        if (typeof item !== 'string') {
          index.push('', '## ' + item.label, '');
          item.items.forEach(visit);
          return;
        }
        const source = fs.readFileSync(path.join(__dirname, 'docs', item + '.md'), 'utf8').replace(/\r\n/g, '\n');
        const [, meta, body] = source.match(/^---\n([\s\S]+?)\n---\n([\s\S]*)$/);
        const title = meta.match(/^title: (.+)$/m)[1];
        const description = meta.match(/^description: (.+)$/m)?.[1];
        const output = path.join(outDir, 'markdown', item + '.md');
        fs.mkdirSync(path.dirname(output), {recursive: true});
        const content = body.trim().replace(/^:::(tip|warning|note) *(.*)$/gm, (_, type, text) =>
          '**' + (text || type) + '**\n').replace(/^:::$/gm, '')
          .replace(/!\[([^\]]*)\]\(<?(\.\.\/\.\.\/screenshots\/[^)>]+)>?\)/g, (_, alt, file) =>
            '![' + alt + '](' + new URL(file, 'https://raw.githubusercontent.com/dannys0n/AtlasNetUnity/main/website/docs/' + item + '.md') + ')');
        fs.writeFileSync(output, '# ' + title + '\n\n' + content + '\n');
        index.push('- [' + title + '](' + new URL(item + '.md', base) + ')' + (description ? ': ' + description : ''));
      }
      sidebar.forEach(visit);
      fs.writeFileSync(path.join(outDir, 'llms.txt'), index.join('\n') + '\n');
    },
  };
};
