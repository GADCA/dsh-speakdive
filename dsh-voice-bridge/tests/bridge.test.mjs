// Run with node dsh-voice-bridge/tests/bridge.test.mjs. All file I/O, child
// processes, timers for polling and DSH services are replaced in this process.
import test from 'node:test'
import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'
import cp from 'node:child_process'
import { syncBuiltinESMExports } from 'node:module'
import { EventEmitter } from 'node:events'
import { apply } from '../index.js'

const flush = () => new Promise((resolve) => setImmediate(resolve))
const A = 'cmd-001.json'
const B = 'cmd-002.json'

async function fixture(t, opts = {}) {
  let now = Date.now()
  const disk = new Map()
  const events = {}
  const deliveries = [], prompts = [], launches = [], cancels = [], synths = []
  const put = (file, value) => disk.set(path.normalize(file), JSON.stringify(value))
  const get = (file) => JSON.parse(disk.get(path.normalize(file)) || 'null')
  const has = (file) => disk.has(path.normalize(file))
  const missing = () => { throw Object.assign(Error('not present in test'), { code: 'ENOENT' }) }
  const fileOps = {
    mkdirSync() {}, appendFileSync() {}, existsSync: has,
    readFileSync: (k) => disk.get(k) ?? missing(),
    writeFileSync: (k, data) => disk.set(k, data),
    statSync: (k) => has(k) ? { mtimeMs: now, size: 16 } : missing(),
    unlinkSync: (k) => disk.delete(k),
    renameSync(k, to) {
      if (!has(k)) missing()
      disk.set(to, disk.get(k))
      disk.delete(k)
      if (path.basename(to) === 'last-delivery.json') deliveries.push(get(to))
    },
    readdirSync(dir, options) {
      return [...disk.keys()].filter(k => path.dirname(k) === dir)
        .map(k => options?.withFileTypes ? { name: path.basename(k), isFile: () => true } : path.basename(k))
    },
  }
  for (const [key, fn] of Object.entries(fileOps)) t.mock.method(fs, key, fn)
  t.mock.method(cp, 'spawn', (exe, args, config) => {
    launches.push({ exe, args, config })
    const child = new EventEmitter()
    child.unref = () => {}
    queueMicrotask(() => opts.failSpawn ? child.emit('error', Object.assign(Error('missing'), { code: 'ENOENT' })) : child.emit('spawn'))
    return child
  })
  syncBuiltinESMExports()
  let poll, dispose
  t.mock.method(globalThis, 'setInterval', (fn, interval) => {
    assert.equal(interval, 100)
    poll = fn
  })
  t.mock.method(Date, 'now', () => now)
  t.after(() => {
    dispose?.()
    t.mock.restoreAll()
    syncBuiltinESMExports()
  })
  const agent = { model: { current: () => ({ provider: 'mock', model: 'voice', reasoningEffort: 'low' }), select() {} } }
  const created = []
  const ctx = {
    on(name, cb) { events[name] = cb },
    effect(cb) { dispose = cb() },
    agents: { get: () => agent },
    workspaceRegistry: { async resolveByPath() { return { id: 'test-workspace' } } },
    sessionController: {
      async create(req) { created.push(req); return { sessionId: 'new-session' } },
      async rename() {},
      async prompt(req, signal) {
        prompts.push(req)
        await opts.prompt?.(req, signal)
      },
      async cancel(req) { cancels.push(req) },
    },
    get(name) {
      if (name === 'llm' && opts.stream) return { stream: opts.stream }
      if (name === 'textToSpeech') return {
        resolve({ text }) { return { text } },
        async *synthesize({ text }, signal) {
          synths.push({ text, signal })
          await opts.tts
          yield Buffer.from([0, 0, 1, 0])
        },
      }
    },
  }
  put('state/state.json', { sessionId: 'test', processed: [], skipped: [] })
  const start = () => apply(ctx, { inboxDir: 'inbox', stateDir: 'state', workspacePath: 'fake', conversationEndCheck: false, ...opts.config })
  await start()
  const emit = (type, data = {}) => events['session/event']({ id: 'test' }, { type, data })
  return {
    disk, put, get, has, deliveries, prompts, cancels, launches, synths, emit, created,
    stop: () => dispose(),
    reload: async () => { dispose(); await start(); await flush() },
    beforeTool: (name) => events['tools/pre-execute']({ agent: { id: 'test' }, name }, () => ({ kind: 'next' })),
    tick: async (ms = 100) => { now += ms; poll(); await flush() },
    command: (file, text, extra) => put('inbox/' + file, { tFinal: now, text, ...extra }),
    mark: (file) => disk.set(path.join('state', 'cancel', file), ''),
    reply: () => get('state/reply.json'),
    ack: () => get('state/last-delivery.json'),
    stream: (text) => events['agent/assistant-stream']({ agent: { id: 'test' }, frame: { type: 'chunk', chunk: { type: 'text-delta', text } } }),
    complete(text, turn = 1) {
      emit('assistant/message', { turn, message: { content: [{ type: 'text', text }] } })
      emit('turn/end', { turn, reason: { kind: 'completed' } })
    },
  }
}

test('heartbeat is written at startup, refreshed after five seconds and stops with the plugin', async t => {
  const h = await fixture(t)
  const start = Date.now()
  const { instanceId } = h.get('state/heartbeat.json')
  assert.ok(instanceId)
  assert.deepEqual(h.get('state/heartbeat.json'), { at: start, version: 2, instanceId })
  await h.tick(4900)
  assert.equal(h.get('state/heartbeat.json').at, start)
  await h.tick(100)
  assert.equal(h.get('state/heartbeat.json').at, start + 5000)
  assert.equal(h.get('state/heartbeat.json').instanceId, instanceId)
  h.stop()
  await h.tick(5000)
  assert.equal(h.get('state/heartbeat.json').at, start + 5000)
})

test('reload retires accepted commands, including legacy files waiting behind a classifier', async t => {
  const wait = Promise.withResolvers()
  const h = await fixture(t, { async *stream() { await wait.promise; yield { type: 'text-delta', text: 'low' } } })
  const { instanceId } = h.get('state/heartbeat.json')
  h.command(A, '查天气', { instanceId })
  h.command(B, '打开记事本')
  await h.tick()
  assert.equal(h.deliveries.filter(x => x.status === 'accepted').length, 2)
  await h.reload()
  assert.notEqual(h.get('state/heartbeat.json').instanceId, instanceId)
  assert.ok(h.has('state/skipped/' + A) && h.has('state/skipped/' + B))
  assert.equal(h.deliveries.filter(x => x.status === 'cancelled').length, 2)
  wait.resolve()
  await h.tick()
  assert.equal(h.prompts.length, 0)
  assert.equal(h.launches.length, 0)
  assert.equal(h.reply(), null)
})

test('reload cancels submitted work and discards stale instance commands without breaking legacy inputs', async t => {
  const h = await fixture(t)
  const { instanceId } = h.get('state/heartbeat.json')
  h.command(A, '查天气', { instanceId })
  await h.tick()
  assert.equal(h.ack().status, 'delivered')
  await h.reload()
  assert.equal(h.cancels.length, 1)
  assert.equal(h.ack().status, 'cancelled')
  h.command(B, '打开记事本', { instanceId })
  await h.tick()
  assert.equal(h.ack().status, 'cancelled')
  assert.equal(h.launches.length, 0)
  h.command('cmd-003.json', '今天几号')
  await h.tick()
  assert.equal(h.reply().file, 'cmd-003.json')
  assert.equal(h.reply().instanceId, h.get('state/heartbeat.json').instanceId)
})

test('a missing DSH session is recreated via the async 0.4 workspace API, with the same request id', async t => {
  const h = await fixture(t, { prompt(req) { if (req.sessionId === 'test') throw Error('unknown session') } })
  h.command(A, 'hello')
  await h.tick()
  await h.tick(300)
  assert.deepEqual(h.created, [{ workspaceId: 'test-workspace', agentPreset: 'standard' }])
  assert.equal(h.prompts.length, 2)
  assert.equal(h.prompts[0].requestId, h.prompts[1].requestId)
  assert.equal(h.ack().status, 'delivered')
  assert.equal(h.ack().sessionId, 'new-session')
})

test('unrelated typed turns cannot take the reply slot of a voice command', async t => {
  const h = await fixture(t)
  h.command(A, '查天气')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.emit('user/message', { rpcId: 'desktop:abc', source: { kind: 'user' } })
  h.complete('不属于语音指令。')
  await flush()
  assert.equal(h.reply(), null)
  h.emit('turn/start', { turn: 2 })
  h.emit('user/message', { rpcId: 'voice-wake:' + A, source: { kind: 'user' } })
  h.complete('今天晴。', 2)
  await flush()
  assert.equal(h.reply().file, A)
  assert.equal(h.reply().text, '今天晴。')
})

test('immediate acknowledgement and cancellation during classification, even if the provider ignores abort', async t => {
  const wait = Promise.withResolvers()
  const h = await fixture(t, { async *stream() { await wait.promise; yield { type: 'text-delta', text: 'low' } } })
  h.command(A, '查询天气')
  await h.tick()
  assert.equal(h.ack().status, 'accepted')
  h.put('state/control.json', { action: 'cancel', file: A })
  await h.tick()
  assert.equal(h.ack().status, 'cancelled')
  wait.resolve()
  await h.tick()
  assert.equal(h.prompts.length, 0)
  assert.equal(h.cancels.length, 0)
  assert.ok(h.has('state/skipped/' + A))
})

test('flags cancel separate queued commands without dropping the active one, even before arrival', async t => {
  const h = await fixture(t)
  h.command(A, '查天气')
  h.command(B, '打开记事本')
  await h.tick()
  h.mark(B)
  h.mark('cmd-003.json')
  await h.tick()
  h.command('cmd-003.json', '打开计算器')
  await h.tick()
  assert.equal(h.cancels.length, 0)
  assert.equal(h.prompts.length, 1)
  assert.ok(!h.has('state/cancel/' + B))
  h.emit('turn/start', { turn: 1 })
  h.complete('今天晴。')
  await h.tick()
  assert.equal(h.reply().file, A)
  assert.equal(h.launches.length, 0)
  assert.ok(h.has('state/skipped/cmd-003.json'))
})

test('active manual cancel works, stale events do not answer a newer command', async t => {
  const h = await fixture(t)
  h.command(A, '先看一下')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.put('state/control.json', { action: 'cancel' })
  await h.tick()
  assert.equal(h.cancels.length, 1)
  assert.equal((await h.beforeTool('read')).kind, 'deny')
  h.command(B, '新的指令')
  await h.tick()
  h.emit('turn/start', { turn: 1, rpcId: 'voice-wake:' + A })
  h.complete('旧回复。')
  assert.equal(h.reply(), null)
  h.emit('turn/start', { turn: 2 })
  assert.equal((await h.beforeTool('read')).kind, 'next')
  h.complete('晚到旧回复。')
  h.complete('新回复。', 2)
  await flush()
  assert.equal(h.reply().file, B)
  assert.equal(h.reply().text, '新回复。')
})

test('cancelling after turn/end aborts TTS and cannot overwrite a newer local reply', async t => {
  const wait = Promise.withResolvers()
  const h = await fixture(t, { tts: wait.promise })
  h.command(A, '第一句')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.stream('旧回复。')
  h.complete('旧回复。')
  await flush()
  assert.equal(h.synths.length, 1)
  h.mark(A)
  h.command(B, '现在几点了？')
  await h.tick()
  assert.equal(h.synths[0].signal.aborted, true)
  assert.equal(h.reply().file, B)
  wait.resolve()
  await h.tick()
  assert.equal(h.reply().file, B)
  assert.ok(![...h.disk.keys()].some(k => k.endsWith('.wav')))
})

test('silent command suppresses both prefetch and final TTS, while progress hides raw code', async t => {
  const h = await fixture(t)
  h.command(A, '读一下文件', { ttsEnabled: false })
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.emit('assistant/message', { message: { content: [{ type: 'tool-call', name: 'pwsh', arguments: { command: 'SENSITIVE' } }] } })
  const progress = h.get('state/progress.json')
  assert.equal(progress.file, A)
  assert.equal(progress.detail, '执行本地操作')
  assert.ok(!JSON.stringify(progress).includes('SENSITIVE'))
  h.emit('step/start')
  h.stream('完成。')
  h.complete('完成。')
  await flush()
  assert.equal(h.synths.length, 0)
  assert.equal(h.reply().file, A)
  assert.equal(h.reply().audioPath, undefined)
})

test('intermediate narration and tool calls are never used as final answers', async t => {
  const h = await fixture(t)
  h.command(A, '看看浏览器里的天气')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.emit('assistant/message', { message: { content: [
    { type: 'text', text: '我来打开看看。' }, { type: 'tool-call', name: 'cua_run_code', arguments: {} },
  ] } })
  h.emit('tool/result', { message: { isError: false } })
  h.emit('turn/end', { turn: 1, reason: { kind: 'completed' } })
  await flush()
  assert.equal(h.get('state/progress.json').state, 'error')
  assert.equal(h.synths.length, 0)
  assert.equal(h.has(path.join('state', 'reply.json')), false)
})

test('a hard tool error blocks unconfirmed success speech, even if a parallel sibling succeeded', async t => {
  const h = await fixture(t)
  h.command(A, '请在文档里写一个标题')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.emit('step/start')
  h.emit('tool/result', { message: { isError: true } })
  h.emit('tool/result', { message: { isError: false } })
  h.emit('step/start')
  h.stream('我已经写好了。')
  h.complete('我已经写好了。')
  await flush()
  assert.equal(h.reply().resultUnconfirmed, true)
  assert.match(h.reply().text, /待核实[\s\S]+我已经写好了/)
  assert.doesNotMatch(h.reply().speechText, /已经写好/)
  assert.ok(h.synths.every(s => !s.text.includes('已经写好')))
  assert.equal(h.get('state/progress.json').stage, '结果待核实')
})

test('a later successful retry allows the final answer to be spoken', async t => {
  const h = await fixture(t)
  h.command(A, '请检查文档标题')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.emit('step/start')
  h.emit('tool/result', { error: 'temporary error' })
  h.emit('step/start')
  h.emit('tool/result', { message: { isError: false } })
  h.complete('标题是周末计划。')
  await flush()
  assert.equal(h.reply().resultUnconfirmed, undefined)
  assert.equal(h.reply().speechText, '标题是周末计划。')
})

test('expired commands cannot replay and valid JSON cannot reset the retry budget', async t => {
  const h = await fixture(t, { prompt() { throw Error('offline') } })
  h.command(A, '打开记事本', { tFinal: Date.now() - 86400000 })
  h.command(B, '查询天气')
  for (let i = 0; i < 6; i++) await h.tick(1000)
  assert.equal(h.launches.length, 0)
  assert.equal(h.prompts.length, 3)
  assert.ok(h.prompts.every(x => x.requestId === 'voice-wake:' + B))
  assert.ok(h.has('state/skipped/' + A))
  assert.ok(h.has('state/failed/' + B))
  assert.equal(h.ack().status, 'error')
})

test('missing turn/start does not block the queue or retry an accepted prompt', async t => {
  const h = await fixture(t)
  h.command(A, '等待宿主')
  await h.tick()
  assert.equal(h.ack().status, 'delivered')
  await h.tick(30000)
  assert.equal(h.ack().status, 'error')
  assert.equal(h.cancels.length, 1)
  h.command(B, '今天星期几')
  await h.tick()
  assert.equal(h.reply().file, B)
  assert.equal(h.prompts.length, 1)
})

test('started turns can run beyond the queue and host startup deadlines', async t => {
  const h = await fixture(t)
  h.command(A, '执行较长的任务')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  await h.tick(120000)
  h.complete('处理完了。')
  await flush()
  assert.equal(h.reply().file, A)
  assert.equal(h.cancels.length, 0)
})

test('a marker written between two scans also stops pre-execution and reply generation', async t => {
  const h = await fixture(t)
  h.command(A, '查看文件')
  await h.tick()
  h.emit('turn/start', { turn: 1 })
  h.mark(A)
  const result = await h.beforeTool('read')
  assert.equal(result.kind, 'deny')
  h.complete('迟来的回答。')
  await flush()
  assert.equal(h.reply(), null)
  assert.equal(h.synths.length, 0)
  assert.equal(h.ack().status, 'cancelled')
})

test('asynchronous launch failure is not delivered and never falls through to a second attempt', async t => {
  const h = await fixture(t, { failSpawn: true })
  h.command(A, '请帮我打开记事本。')
  await h.tick()
  await h.tick()
  assert.equal(h.launches.length, 1)
  assert.equal(h.prompts.length, 0)
  assert.equal(h.reply(), null)
  assert.deepEqual(h.deliveries.map(d => d.status), ['accepted', 'error'])
})

test('local app override accepts absolute .exe only and shares brief context with the next turn', async t => {
  const h = await fixture(t)
  h.put('state/local-apps.json', { editor: { path: 'D:\\Test\\Editor.exe', aliases: ['测试编辑器'], args: ['ignored'] } })
  h.command(A, '把测试编辑器给我点开。')
  await h.tick()
  assert.equal(h.launches[0].exe, 'D:\\Test\\Editor.exe')
  assert.deepEqual(h.launches[0].args, [])
  assert.equal(h.reply().text, '正在启动测试编辑器。')
  assert.equal(h.reply().file, A)
  h.command(B, '把它最大化')
  await h.tick()
  assert.match(h.prompts[0].content[0].text, /请求启动测试编辑器/)
})

test('README Notepad follow-up and equivalent references retain the application name', async t => {
  const h = await fixture(t)
  for (const [index, prefix] of ['在里面', '在里边', '在上面', '在其中'].entries()) {
    const file = 'cmd-note-' + index + '.json'
    h.command('cmd-open-' + index + '.json', '打开记事本')
    await h.tick()
    h.command(file, prefix + '写一份周末采购清单')
    await h.tick()
    assert.match(h.prompts[index].content[0].text, /请求启动记事本.*\n在.+写一份周末采购清单/)
    h.emit('turn/start', { turn: index })
    h.complete('写好了。', index)
    await flush()
    assert.equal(h.reply().file, file)
  }
})

test('aborted, failed and empty host turns end with a correlated status and no speech', async t => {
  const h = await fixture(t)
  for (const [index, kind] of ['aborted', 'error', 'completed'].entries()) {
    const file = 'cmd-turn-' + index + '.json'
    h.command(file, '测试')
    await h.tick()
    h.emit('turn/start', { turn: index })
    h.emit('turn/end', { turn: index, reason: { kind } })
    const progress = h.get('state/progress.json')
    assert.equal(progress.file, file)
    assert.equal(progress.state, kind === 'aborted' ? 'cancelled' : 'error')
    assert.equal(h.reply(), null)
    assert.equal(h.synths.length, 0)
  }
})

test('aliases extend defaults, untrusted paths and multi-action commands do not launch', async t => {
  const h = await fixture(t)
  h.put('state/local-apps.json', { edge: { aliases: ['AG'] }, other: { aliases: ['测试'], path: 'relative.exe' } })
  h.command(A, '打开AG')
  await h.tick()
  assert.match(h.launches[0].exe, /msedge\.exe$/i)
  h.command(B, '打开测试')
  await h.tick()
  assert.equal(h.prompts[0].content[0].text, '打开测试')
  h.emit('turn/start', { turn: 1 })
  h.complete('没找到。')
  await flush()
  h.command('cmd-003.json', '打开记事本然后输入测试')
  await h.tick()
  assert.equal(h.prompts.length, 2)
  assert.equal(h.launches.length, 1)
})
