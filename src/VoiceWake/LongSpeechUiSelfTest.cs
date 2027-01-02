using System.Text.Json;

namespace VoiceWake;

internal sealed partial class TrayContext
{
    private void CheckLongSpeechUi(string dialogue)
    {
        static void Check(bool success, string label)
        {
            if (!success) throw new InvalidOperationException("Long speech UI: " + label);
        }
        void Voice(string text)
        {
            _engine.SimulateInputState(EngineState.Woken);
            _engine.SimulateInputState(EngineState.Recognizing);
            _engine.SimulateInputState(EngineState.Showing);
            OnFinalText(text, handsFree: true);
        }
        string Sent()
        {
            using var message = JsonDocument.Parse(File.ReadAllBytes(
                Path.Combine(dialogue, "inbox", _dialogue.Active ?? throw new InvalidOperationException("missing question"))));
            return message.RootElement.GetProperty("text").GetString()!;
        }

        StartChat();
        Voice("我在研究一个很复杂的问题。");
        string prior = _dialogue.Active!;
        Voice("我的意思是，应该怎么把时间安排好");
        Check(_dialogue.Active != prior && File.Exists(Path.Combine(dialogue, "cancel", prior)) &&
            Sent() == "我在研究一个很复杂的问题，我的意思是，应该怎么把时间安排好",
            "replace unanswered request with the complete question");
        Voice("为什么白天看不见星星");
        Check(Sent() == "为什么白天看不见星星", "independent question not joined");
        _questionSentAt -= 3000;
        Voice("比如说星星是怎么发光的");
        Check(Sent() == "比如说星星是怎么发光的", "late remark starts fresh");
        Voice("我想谈谈我的时间安排，我说完了。");
        Voice("还有一点，为什么要这么做");
        Check(Sent() == "还有一点，为什么要这么做", "never join past an explicit finish");
        Voice("新任务，整理文档");
        Check(_desk.Proposal == "整理文档" && _dialogue.Active == null, "keep action approval isolated");
        ShowInputDraft("关闭所有窗口", "本次收音已达上限");
        Check(_desk.Proposal == null && _lastReply == "关闭所有窗口" && _lastAudio == null &&
            _overlay.AccessibleName!.Contains("未发送") && _bridge.Active == null && _dialogue.Active == null,
            "draft readable, no voice, approval or tool submission");
        Voice("确认执行");
        Check(_bridge.Active == null && _desk.Proposal == null, "cannot authorize discarded command");
        _overlay.ShowListening("");
        _overlay.ShowPartial("我有三个想法");
        _overlay.ShowListeningHint("可以接着说");
        Check(_overlay.AccessibleName!.Contains("可以接着说"), "pause hint");
        _overlay.ShowListeningHint("还可说 8 秒");
        _overlay.ShowPartial("还有一个问题");
        Check(_overlay.AccessibleName!.Contains("还可说 8 秒"), "countdown survives partial");
        _overlay.ShowListening("");
        Check(!_overlay.AccessibleName!.Contains("还可说"), "reset hint for next input");
        EndChat(false);
        Console.WriteLine("Long speech UI: safe continuation, cancellation, drafts and listening hints passed.");
    }
}
