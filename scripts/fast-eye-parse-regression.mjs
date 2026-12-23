// FastEye rework regression: run from repo with `node scripts/fast-eye-parse-regression.mjs`.
// Uses the real normalizeFastUtterance/normalizeFastTarget/parseFastVoiceIntent functions extracted
// from dsh-voice-bridge/index.js; no browser, microphone, screen capture or model call is made.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const src = fs.readFileSync(path.join(root, 'dsh-voice-bridge', 'index.js'), 'utf8');
const start = src.indexOf('  function normalizeFastUtterance');
const end = src.indexOf('  function runFastWindowHelper');
if (start < 0 || end < 0) throw new Error('cannot find FastVoice parser functions');

const testConfig = { localApps: {
  edge: { aliases: ['edge', 'edge浏览器', '微软edge', '微软浏览器', '浏览器', 'a浏览器', 'age浏览器', '艾吉浏览器', 'a级浏览器'] },
  wechat: { aliases: ['微信', '微信电脑版', 'wechat'] },
} };
const parse = new Function('config', 'DEFAULTS', src.slice(start, end) + '\nreturn parseFastVoiceIntent;')(testConfig, testConfig);

const cases = [
  ['点击下面的A浏览器。', { action: 'open', target: 'A浏览器' }],
  ['点击下面的age浏览器。', { action: 'open', target: 'age浏览器' }],
  ['我微信都不见了呀，把微信给我点出来。', { action: 'open', target: '微信' }],
  ['点击微信。', { action: 'open', target: '微信' }],
  ['点击微信里面的公众号。', { action: 'click', target: '微信里面的公众号' }],
  ['点击爸爸。', { action: 'click', target: '爸爸' }],
  ['点击阅读', { action: 'click', target: '阅读' }],
  ['点击一下屏幕上的保存', { action: 'click', target: '保存' }],
  ['把我的DBC harnessney最小化。', { action: 'minimize', target: 'DBC harnessney' }],
  ['再把我的paperthink最小化。', { action: 'minimize', target: 'paperthink' }],
  ['把notepad最小化', { action: 'minimize', target: 'notepad' }],
  ['点开notepad', { action: 'open', target: 'notepad' }],
  ['很好，你再把我的deept也点开。', { action: 'open', target: 'deept' }],
  // These are conversation-closing phrases, not window commands. They must go to the LLM.
  ['好的，你退一下吧。', null],
  ['你退下吧。', null],
  ['回去吧。', null],
  ['把音量调小', null],
];

let failed = 0;
for (const [text, expect] of cases) {
  const got = parse(text);
  const ok = expect === null ? got === null : !!got && got.action === expect.action && got.target === expect.target;
  if (!ok) failed++;
  console.log((ok ? 'PASS ' : 'FAIL ') + JSON.stringify(text) + ' -> ' + (got ? JSON.stringify(got) : 'null'));
}
console.log(`${cases.length - failed}/${cases.length} parse cases passed`);
process.exitCode = failed ? 1 : 0;
