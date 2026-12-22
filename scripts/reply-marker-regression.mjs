import assert from 'node:assert/strict'
import { cleanSpokenText, stripFollowUpMarker } from '../dsh-voice-bridge/index.js'

const cases = [
  {
    name: 'END_CONVERSATION is stripped and sets endConversation',
    input: '好的，有需要再叫我。\n[[END_CONVERSATION]]',
    text: '好的，有需要再叫我。', followUp: false, end: true,
  },
  {
    name: 'end marker in Chinese brackets is accepted',
    input: '好的，先这样。\n【【结束对话】】',
    text: '好的，先这样。', followUp: false, end: true,
  },
  {
    name: 'old FOLLOW_UP marker still works and does not end',
    input: '你想喝点什么？\n[[FOLLOW_UP]]',
    text: '你想喝点什么？', followUp: true, end: false,
  },
  {
    name: 'both markers: end wins',
    input: '好，那先这样。[[FOLLOW_UP]] [[END_CONVERSATION]]',
    text: '好，那先这样。', followUp: false, end: true,
  },
  {
    name: 'normal answer gets neither marker',
    input: '深圳今天多云，12℃到17℃。',
    text: '深圳今天多云，12℃到17℃。', followUp: false, end: false,
  },
  {
    name: 'double-bracket array is not mistaken for a marker',
    input: '数组 [[1,2]] 是合法 JSON。',
    text: '数组 [[1,2]] 是合法 JSON。', followUp: false, end: false,
  },
  {
    name: 'streaming final marker still never reaches TTS sanitizer',
    input: '好的，去忙吧。\n[[END_CONVERSATION]]',
    text: '好的，去忙吧。', followUp: false, end: true, spoken: '好的，去忙吧。',
  },
]

let passed = 0
for (const c of cases) {
  const got = stripFollowUpMarker(c.input)
  const spoken = c.spoken === undefined ? undefined : cleanSpokenText(c.input)
  try {
    assert.equal(got.text, c.text)
    assert.equal(got.followUp, c.followUp)
    assert.equal(got.endConversation, c.end)
    if (spoken !== undefined) assert.equal(spoken, c.spoken)
    passed++
    console.log(`PASS ${c.name}`)
  } catch (e) {
    console.log(`FAIL ${c.name}`)
    console.log('  got:', JSON.stringify(got), spoken === undefined ? '' : JSON.stringify(spoken))
  }
}
console.log(`${passed}/${cases.length} reply marker cases passed`)
if (passed !== cases.length) process.exit(1)
