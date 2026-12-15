// 自动续听标记解析的纯函数测试（不需要 DSH / VoiceWake 在运行）。
// 运行：node dsh-voice-bridge/tests/followup.test.mjs
import assert from 'node:assert/strict'
import { stripFollowUpMarker } from '../index.js'

const cases = [
  // [raw, expected text, expected followUp]
  ['你想喝点什么？\n[[FOLLOW_UP]]', '你想喝点什么？', true],
  ['先告诉我你想打开哪个浏览器。 [[FOLLOW_UP]]  ', '先告诉我你想打开哪个浏览器。', true],
  ['要我现在打开吗？\n\n[[follow_up]]\n', '要我现在打开吗？', true],
  ['[[FOLLOW_UP]]\n你选哪一个？', '你选哪一个？', true],
  ['A 还是 B？【【继续聆听】】', 'A 还是 B？', true],
  ['A 还是 B？【【FOLLOW_UP】】', 'A 还是 B？', true],
  ['[[FOLLOWUP]]\n还要别的吗？', '还要别的吗？', true],
  ['[[CONTINUE_LISTEN]]\n要打开吗？', '要打开吗？', true],
  ['[[FOLLOW_UP]][[FOLLOW_UP]]\n还有问题吗？', '还有问题吗？', true],
  ['带 [[FOLLOW_UP]] 的文本', '带 的文本', true],
  ['[[FOLLOW_UP]]', '', true],
  ['已经打开了，你看一下。', '已经打开了，你看一下。', false],
  ['好的，那先这样。', '好的，那先这样。', false],
  ['数组 [[1,2]] 是合法 JSON。', '数组 [[1,2]] 是合法 JSON。', false],
  ['第一行\n第二行', '第一行\n第二行', false],
  ['', '', false],
  [null, '', false],
  [undefined, '', false],
]

let pass = 0
for (const [raw, text, followUp] of cases) {
  const got = stripFollowUpMarker(raw)
  try {
    assert.equal(got.followUp, followUp, `followUp for ${JSON.stringify(raw)}`)
    assert.equal(got.text, text, `text for ${JSON.stringify(raw)}`)
    pass++
  } catch (e) {
    console.error('FAIL:', JSON.stringify(raw), '=>', JSON.stringify(got), 'expected', JSON.stringify({ text, followUp }))
    process.exitCode = 1
  }
}

// 任何残留的标记都会在展示/TTS 文本里可见，因此这里再做一次全局断言。
for (const [raw] of cases) {
  const got = stripFollowUpMarker(raw)
  assert.ok(!/FOLLOW|继续聆听|继续对话|继续追问/i.test(got.text), `marker leaked: ${JSON.stringify(raw)} -> ${JSON.stringify(got.text)}`)
}

console.log(`followup parser: ${pass}/${cases.length} passed`)
