import assert from 'node:assert/strict'
import { cleanSpokenText } from '../dsh-voice-bridge/index.js'

const cases = [
  {
    name: 'weather markdown citation link: keep label, drop URL',
    input: '深圳今天多云，[12℃到17℃](https://www.nmc.cn/publish/forecast/AGD/shenzuo.html)，东北风3到4级。早晚偏凉，出门记得穿件外套。',
    expect: '深圳今天多云，12℃到17℃，东北风3到4级。早晚偏凉，出门记得穿件外套。',
  },
  {
    name: 'bare https URL removed',
    input: '详情见 https://example.com/a?b=1&c=2，然后告诉我。',
    expect: '详情见，然后告诉我。',
  },
  {
    name: 'bare www URL removed without scheme',
    input: '去 www.example.cn 看看。',
    expect: '去 看看。',
  },
  {
    name: 'markdown image removed entirely',
    input: '结果如下图：![示意图](https://example.com/a.png)。',
    expect: '结果如下图。',
  },
  {
    name: 'fenced code block removed',
    input: '代码是这样的：\n```python\nprint("hello")\n```\n已经运行好了。',
    expect: '代码是这样的：已经运行好了。',
  },
  {
    name: 'unclosed fenced code removed while streaming',
    input: '我写了一段：\n```js\nconst secret = 42',
    expect: '我写了一段：',
  },
  {
    name: 'inline code removed without reading code text',
    input: '执行 `Remove-Item C:\\temp\\x` 这个命令。',
    expect: '执行 这个命令。',
  },
  {
    name: 'partial markdown link while streaming keeps label, drops URL fragment',
    input: '温度[12℃到17℃](https://www.nmc.cn/publish/forecast',
    expect: '温度12℃到17℃',
  },
  {
    name: 'numeric citations not pronounced',
    input: '今天晴天[1]，适合出门[^2]。',
    expect: '今天晴天，适合出门。',
  },
  {
    name: 'bold/italic/heading/list markers removed',
    input: '## 今日建议\n- **带伞**：有雨。\n- *外套*：降温。',
    expect: '今日建议 带伞：有雨。外套：降温。',
  },
  {
    name: 'code-only reply becomes empty (caller uses screen pointer)',
    input: '```json\n{"ok": true, "value": 42}\n```',
    expect: '',
  },
  {
    name: 'HTML tags and entities cleaned',
    input: '结果<br>是 <b>22℃</b> &amp; 晴。',
    expect: '结果 是 22℃ & 晴。',
  },
  {
    name: 'normal Chinese response unchanged',
    input: '深圳今天多云，12℃到17℃，东北风3到4级。早晚偏凉，出门记得穿件外套。',
    expect: '深圳今天多云，12℃到17℃，东北风3到4级。早晚偏凉，出门记得穿件外套。',
  },
]

let passed = 0
for (const c of cases) {
  const got = cleanSpokenText(c.input)
  try {
    assert.equal(got, c.expect)
    passed++
    console.log(`PASS ${c.name}`)
  } catch {
    console.log(`FAIL ${c.name}`)
    console.log(`  expected: ${JSON.stringify(c.expect)}`)
    console.log(`  got:      ${JSON.stringify(got)}`)
  }
}
console.log(`${passed}/${cases.length} speech sanitize cases passed`)
if (passed !== cases.length) process.exit(1)
