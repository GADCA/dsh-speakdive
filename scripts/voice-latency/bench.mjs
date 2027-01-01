// Real file bridge and dialogue client. Only model output and PCM generation are simulated.
import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { createHash } from 'node:crypto'
import fs from 'node:fs'
import path from 'node:path'
import { setTimeout as wait } from 'node:timers/promises'
import { fileURLToPath } from 'node:url'
import { apply } from '../../dsh-voice-bridge/index.js'

const here = path.dirname(fileURLToPath(import.meta.url))
const output = path.resolve(here, '../../dist/voice-latency')
assert.equal(path.relative(output, fs.realpathSync(output)), '', 'Unexpected output directory link')
const root = fs.mkdtempSync(path.join(output, 'session-'))
const session = path.basename(root)
const model = []
const first = '海水里含有盐。', second = '因此是咸的。'
const modelPauseMs = 1000, ttsDelayMs = 80, bridgePollMs = 100
let dispose
const host = {
  on() {}, effect(start) { dispose = start() }, agents: { get() {} },
  get(name) {
    if (name === 'agentDefaultModel') return { currentSelection: () => ({ provider: 'mock', model: 'offline' }) }
    if (name === 'llm') return {
      async *stream(req) {
        assert.equal(req.tools, undefined)
        const row = { firstDeltaUtc: Date.now(), synthesis: [] }
        model.push(row)
        const start = performance.now()
        yield { type: 'text-delta', text: first }
        await wait(modelPauseMs)
        row.gapMs = performance.now() - start
        yield { type: 'text-delta', text: second }
        row.modelEndUtc = Date.now()
      },
    }
    if (name === 'textToSpeech') return {
      resolve(input) { return input },
      async *synthesize({ text }) {
        const part = { text, startUtc: Date.now() }
        model.at(-1).synthesis.push(part)
        const start = performance.now()
        await wait(ttsDelayMs)
        part.delayMs = performance.now() - start
        yield Buffer.alloc(4800) // 100 ms of silent mono PCM16 at 24 kHz.
      },
    }
  },
}

await apply(host, {
  stateDir: path.join(root, 'voice-bridge'), inboxDir: path.join(root, 'inbox'), workspacePath: root,
  pollMs: bridgePollMs, deepseekTts: true, localFastOpen: false, effortRouter: false, conversationEndCheck: false,
})
try {
  const child = spawn(process.argv[2], [path.join(output, 'bin', 'Latency.dll'), session],
    { cwd: root, windowsHide: true, stdio: 'inherit' })
  const status = await new Promise((resolve, reject) => {
    child.once('error', reject)
    child.once('exit', resolve)
  })
  assert.equal(status, 0, 'Dialogue client failed')
} finally { dispose() }

const client = fs.readFileSync(path.join(root, 'client.jsonl'), 'utf8').trim().split('\n').map(line => JSON.parse(line))
assert.equal(client.length, 12)
assert.equal(model.length, client.length)
const rows = client.map((row, i) => {
  const { synthesis, modelEndUtc } = model[i]
  assert.equal(row.index, i)
  assert.deepEqual(synthesis.map(x => x.text), row.enabled ? [first, second] : [first + second])
  assert.ok(Number.isFinite(modelEndUtc))
  // Both processes share the host UTC clock. Elapsed latency itself uses Stopwatch.
  return { ...row, ...model[i], beforeEnd: row.firstUtc < modelEndUtc, leadMs: modelEndUtc - row.firstUtc }
})
const samples = rows.filter(r => !r.warmup)
function stats(enabled) {
  const group = samples.filter(r => r.enabled === enabled)
  const firstMs = group.map(r => r.firstMs)
  assert.equal(firstMs.length, 5)
  return { firstMs, medianMs: [...firstMs].sort((a, b) => a - b)[2], beforeEnd: group.filter(r => r.beforeEnd).length }
}
const off = stats(false), on = stats(true)
const savedMs = off.medianMs - on.medianMs
const reductionPct = 100 * savedMs / off.medianMs
const sources = ['../../dsh-voice-bridge/index.js', '../../src/VoiceWake/DialogueClient.cs',
  '../../src/VoiceWake/BridgeClient.cs', 'Program.cs', 'bench.mjs', 'run.ps1', 'Latency.csproj']
const sha256 = Object.fromEntries(sources.map(name => [name,
  createHash('sha256').update(fs.readFileSync(path.join(here, name))).digest('hex')]))
const metadata = { session, dateUtc: new Date().toISOString(), node: process.version, platform: process.platform,
  modelPauseMs, ttsDelayMs, bridgePollMs, sha256 }
const f = n => n.toFixed(1)
const range = values => f(Math.min(...values)) + '–' + f(Math.max(...values))
const report = [
  '# SpeakDive 首个 WAV 可读时延对照实验', '',
  '运行批次 ' + session + '，UTC ' + metadata.dateUtc + '。', '',
  '各预热 1 次后，交替关闭和开启分句播报各 5 次。使用同一客户端和语音桥，每轮等回复完成后再启动独立会话。', '',
  '模型首句与第二句间隔设为 1000 毫秒，实测 ' + range(samples.map(r => r.gapMs)) + ' 毫秒。' +
    '每次合成等待设为 80 毫秒，实测 ' + range(samples.flatMap(r => r.synthesis.map(s => s.delayMs))) + ' 毫秒。' +
    '关闭时整段合成一次，开启时每句各合成一次。', '',
  '实际 JS 语音桥每 100 毫秒扫描，C# DialogueClient 每 80 毫秒轮询。客户端从调用 Submit 前计时，到完整读取并校验首个 WAV 为止。' +
    '时延用 Stopwatch 测量，是否早于模型结束按同机 UTC 时间戳判断。', '',
  '| 轮次 | 关闭时延（毫秒） | 关闭早于模型结束 | 开启时延（毫秒） | 开启早于模型结束 |',
  '|---|---:|---|---:|---|',
  ...off.firstMs.map((n, i) => ['', i + 1, f(n), samples[2 * i].beforeEnd ? '是' : '否',
    f(on.firstMs[i]), samples[2 * i + 1].beforeEnd ? '是' : '否', ''].join(' | ').trim()),
  '| 中位数或次数 | ' + f(off.medianMs) + ' | ' + off.beforeEnd + '/5 | ' + f(on.medianMs) + ' | ' + on.beforeEnd + '/5 |', '',
  '中位时延差值（关闭减开启）为 ' + f(savedMs) + ' 毫秒，占关闭组中位数的 ' + f(reductionPct) + '%。', '',
  '本实验使用模拟模型和静音 PCM，未调用真实 DSH、网络或音频设备。结果受固定等待时间、系统调度和轮询相位影响。' +
    '这 5 组数据不能推断真实用户听到首音的时延。', '',
  '运行 .\\scripts\\voice-latency\\run.ps1 可复测。原始数据、预热记录和文件摘要见 dist/voice-latency/' + session + '/result.json。'
].join('\n')
for (const [dir, name] of [[root, 'result'], [output, 'latest']]) {
  fs.writeFileSync(path.join(dir, name + '.json'), JSON.stringify({ metadata, off, on, savedMs, reductionPct, rows }, null, 2) + '\n')
  fs.writeFileSync(path.join(dir, name + '.md'), report + '\n')
}
console.log(report)
