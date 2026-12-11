using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    /// <summary>
    /// ツールの印（tools）を Runtime（Assembly-CSharp）の部品がつないでいることを、ソースで確かめる。
    /// BrainLink は ToolsMessage を SpeechPlayer の OnTools に渡し、頭脳へは何も送らない。
    /// SpeechPlayer は OnTools を SpeechSequencer の OnTools に渡して出てきたアクションを実行し、ShowToolMarks を受けたら
    /// ToolsReported（connection, turn, calls）で知らせる。どちらでも考え中は終わらせず、頭脳へ何も送らない。
    /// 印を出すかどうか・接続の番号・タグの中身・吹き出しへの付け方は Core が受け持ち、SpeechSequencerToolsTests・ToolMarksTests・
    /// ReplyBubbleWriterMarksTests で確かめる。
    /// asmdef から Assembly-CSharp は参照できないので、ソースファイルを読み、コメントと文字列リテラルの中身を除いて調べる。
    /// </summary>
    public class ToolMarksWiringTests
    {
        private const string BrainLinkPath = "VRMate/Runtime/BrainLink.cs";
        private const string SpeechPlayerPath = "VRMate/Runtime/SpeechPlayer.cs";

        // テストからの差し替え用。検査の検出力を Runtime のソースを書き換えずに確かめるため、別のソースファイルを指せる
        private const string BrainLinkOverrideVariable = "VRMATE_TEST_BRAINLINK_SOURCE";
        private const string SpeechPlayerOverrideVariable = "VRMATE_TEST_SPEECHPLAYER_SOURCE";

        private static readonly Regex SequencerField = new Regex(@"(?<![\w.])(?:VRMate\s*\.\s*)?SpeechSequencer\s+@?([A-Za-z_]\w*)\s*[;=]");
        private static readonly Regex ThinkingStateField = new Regex(@"(?<![\w.])(?:VRMate\s*\.\s*)?ThinkingState\s+@?([A-Za-z_]\w*)\s*[;=]");

        // 頭脳へ送る経路（SpeechPlayer は SendMessage アクション経由で BrainLink.TrySend を呼ぶ）
        private static readonly Regex SendToBrain = new Regex(@"(?<![\w@])@?(?:TrySend|Played|Started)\(|(?<![\w.@])new (?:VRMate\.)?SendMessage\(");

        // SpeechPlayer がアクションの種類を見分ける書き方（as・is・case）で、ShowToolMarks のほかの種類
        private static readonly Regex OtherActionCheck = new Regex(@"(?:(?<![\w@])(?:as|is|case) )(?:VRMate\.)?(?:PlayAudio|StopAudio|AppendText|SendMessage|SetExpression|PlayMotion|StopMotion|SetLook|SetPoint)(?!\w)");

        // ---- BrainLink ----

        /// <summary>BrainLink は tools を受けると、その ToolsMessage をそのまま SpeechPlayer の OnTools に渡す。</summary>
        [Test]
        public void BrainLink_HandleMessage_PassesToolsMessageToOnTools()
        {
            var body = Squash(MethodBody(ReadCode(BrainLinkPath, BrainLinkOverrideVariable, "BrainLink"), "HandleMessage"));

            var local = ToolsLocal(body);
            Assert.That(local, Is.Not.Null, "HandleMessage に「var 名前 = message as ToolsMessage;」か「message is ToolsMessage 名前」が無い:\n  " + body);
            var passes = Calls(body, "OnTools").Any(arguments => Regex.IsMatch(arguments, @"^(?:@?[A-Za-z_]\w*:)?@?" + Regex.Escape(local.Groups[1].Value) + "$"));
            Assert.That(passes, Is.True, "HandleMessage に、ToolsMessage を渡す「SpeechPlayer.Instance.OnTools(" + local.Groups[1].Value + ")」が無い:\n  " + body);
        }

        /// <summary>BrainLink は tools を扱った後、頭脳へ何も送らずに return し、無視したメッセージとして警告しない。</summary>
        [Test]
        public void BrainLink_HandleMessage_ReturnsWithoutReplying_ForTools()
        {
            var body = Squash(MethodBody(ReadCode(BrainLinkPath, BrainLinkOverrideVariable, "BrainLink"), "HandleMessage"));
            var local = ToolsLocal(body);
            Assert.That(local, Is.Not.Null, "HandleMessage に「var 名前 = message as ToolsMessage;」か「message is ToolsMessage 名前」が無い:\n  " + body);

            var end = body.IndexOf("return;", local.Index, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(local.Index), "ToolsMessage を扱った後に return が無い（無視したメッセージの警告まで進む）:\n  " + body);
            var region = body.Substring(local.Index, end - local.Index);
            Assert.That(Regex.IsMatch(region, @"(?<![\w@])@?OnTools\("), Is.True, "ToolsMessage を扱う所から次の return までに OnTools の呼び出しが無い:\n  " + region);
            Assert.That(SendToBrain.IsMatch(region), Is.False, "tools を受けて頭脳へ送っている:\n  " + region);
        }

        // ---- SpeechPlayer ----

        /// <summary>SpeechPlayer は、public な event Action&lt;long, long, IReadOnlyList&lt;ToolCall&gt;&gt; ToolsReported（connection, turn, calls）を持つ。</summary>
        [Test]
        public void SpeechPlayer_ExposesToolsReportedEvent()
        {
            ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var player = Type.GetType("VRMate.SpeechPlayer, Assembly-CSharp");
            Assert.That(player, Is.Not.Null, "Assembly-CSharp に VRMate.SpeechPlayer が無い");
            var toolCall = Type.GetType("VRMate.ToolCall, VRMate.Core");
            Assert.That(toolCall, Is.Not.Null, "VRMate.Core に VRMate.ToolCall が無い");

            var reported = player.GetEvent("ToolsReported", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(reported, Is.Not.Null, "SpeechPlayer に public な event ToolsReported が無い");
            var expected = typeof(Action<,,>).MakeGenericType(typeof(long), typeof(long), typeof(IReadOnlyList<>).MakeGenericType(toolCall));
            Assert.That(reported.EventHandlerType, Is.EqualTo(expected), "ToolsReported の型が Action<long, long, IReadOnlyList<ToolCall>> ではない");
        }

        /// <summary>SpeechPlayer の OnTools(ToolsMessage) は、受けた ToolsMessage をそのまま SpeechSequencer の OnTools に渡し、その後でアクションを実行する（RunActions）。</summary>
        [Test]
        public void SpeechPlayer_OnTools_PassesMessageToSequencerThenRunsActions()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var sequencers = FieldNames(code, SequencerField, "SpeechSequencer");
            var method = Method(code, "OnTools");
            Assert.That(method.Parameters.Count, Is.EqualTo(1), "OnTools のパラメーターが 1 つではない");
            Assert.That(method.Parameters[0].Key, Is.EqualTo("ToolsMessage").Or.EqualTo("VRMate.ToolsMessage"), "OnTools のパラメーターが ToolsMessage ではない");

            var body = Squash(method.Body);
            var pass = new Regex(CallOn(sequencers, "OnTools") + @"(?:@?[A-Za-z_]\w*:)?@?" + Regex.Escape(method.Parameters[0].Value) + @"\)").Match(body);
            Assert.That(pass.Success, Is.True, "OnTools の本文に「" + sequencers[0] + ".OnTools(" + method.Parameters[0].Value + ")」が無い:\n  " + body);
            var run = new Regex(@"(?<![\w.@])@?RunActions\(\)").Match(body, pass.Index + pass.Length);
            Assert.That(run.Success, Is.True, "OnTools の本文で、OnTools の後に RunActions() を呼んでいない:\n  " + body);
        }

        /// <summary>SpeechPlayer の OnTools は、考え中（ThinkingState）に触れず、頭脳へ何も送らない。</summary>
        [Test]
        public void SpeechPlayer_OnTools_DoesNotTouchThinkingOrSendToBrain()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var thinkings = FieldNames(code, ThinkingStateField, "ThinkingState");
            var body = Squash(MethodBody(code, "OnTools"));

            var touches = new Regex(@"(?<![\w.@])@?(?:" + string.Join("|", thinkings.Select(Regex.Escape)) + @")\??\.");
            Assert.That(touches.IsMatch(body), Is.False, "OnTools が考え中（" + thinkings[0] + "）に触れている:\n  " + body);
            Assert.That(SendToBrain.IsMatch(body), Is.False, "OnTools が頭脳へ送っている:\n  " + body);
        }

        /// <summary>SpeechPlayer は ShowToolMarks のアクションを受けると、その Connection・Turn・Calls をこの順で ToolsReported に渡して知らせる。</summary>
        [Test]
        public void SpeechPlayer_RaisesToolsReportedWithConnectionTurnAndCalls_ForShowToolMarks()
        {
            var region = ShowToolMarksRegion(ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer"));

            Assert.That(Regex.IsMatch(region, @"(?<![\w@])@?ToolsReported(?!\w)"), Is.True, "ShowToolMarks を扱う所で ToolsReported を読んでいない:\n  " + region);
            var raise = new Regex(@"\((?:@?ToolsReported,)?@?([A-Za-z_]\w*)\.Connection,@?\1\.Turn,@?\1\.Calls\)");
            Assert.That(raise.IsMatch(region), Is.True, "ShowToolMarks を扱う所に「ToolsReported(….Connection, ….Turn, ….Calls)」の形の呼び出しが無い:\n  " + region);
        }

        /// <summary>SpeechPlayer は ShowToolMarks のアクションでは考え中（ThinkingState）に触れず、頭脳へ何も送らない。</summary>
        [Test]
        public void SpeechPlayer_DoesNotTouchThinkingOrSendToBrain_ForShowToolMarks()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var thinkings = FieldNames(code, ThinkingStateField, "ThinkingState");
            var region = ShowToolMarksRegion(code);

            var touches = new Regex(@"(?<![\w.@])@?(?:" + string.Join("|", thinkings.Select(Regex.Escape)) + @")\??\.");
            Assert.That(touches.IsMatch(region), Is.False, "ShowToolMarks を扱う所で考え中（" + thinkings[0] + "）に触れている:\n  " + region);
            Assert.That(SendToBrain.IsMatch(region), Is.False, "ShowToolMarks を扱う所で頭脳へ送っている:\n  " + region);
        }

        // ---- ハーネス ----

        private sealed class MethodInfoInSource
        {
            public string Name;
            public List<KeyValuePair<string, string>> Parameters;
            public string Body;
            public int BodyStart;
        }

        /// <summary>Squash した HandleMessage の本文で、ToolsMessage を受けるローカル変数を宣言している所。Groups[1] が名前。無ければ null。</summary>
        private static Match ToolsLocal(string body)
        {
            var asCast = new Regex(@"(?<![\w.@])(?:var|(?:VRMate\.)?ToolsMessage) @?([A-Za-z_]\w*)=@?[A-Za-z_]\w* as (?:VRMate\.)?ToolsMessage;").Match(body);
            if (asCast.Success)
            {
                return asCast;
            }

            var isPattern = new Regex(@"(?<![\w@])is (?:VRMate\.)?ToolsMessage @?([A-Za-z_]\w*)").Match(body);
            return isPattern.Success ? isPattern : null;
        }

        /// <summary>
        /// SpeechPlayer で ShowToolMarks を扱う所（Squash 済み）。ShowToolMarks を最初に書いたメソッドの中の、その位置から、
        /// 別の種類のアクションを見分ける as・is・case の手前（無ければメソッドの終わり）まで。見つからなければテストを失敗させる。
        /// </summary>
        private static string ShowToolMarksRegion(string code)
        {
            var mention = new Regex(@"(?<![\w@])ShowToolMarks(?!\w)").Match(code);
            Assert.That(mention.Success, Is.True, "SpeechPlayer.cs に ShowToolMarks を扱うコードが無い");
            var method = EnclosingMethod(code, mention.Index);
            Assert.That(method, Is.Not.Null, "ShowToolMarks を扱うメソッドが見つからない");

            var body = Squash(method.Body);
            var start = new Regex(@"(?<![\w@])ShowToolMarks(?!\w)").Match(body).Index;
            var next = OtherActionCheck.Match(body, start);
            var end = next.Success ? next.Index : body.Length;
            return body.Substring(start, end - start);
        }

        private static string PathFor(string overrideVariable, string relativePath)
        {
            var overridePath = Environment.GetEnvironmentVariable(overrideVariable);
            return string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, relativePath) : overridePath;
        }

        /// <summary>ソースを読み、コメントを空白に、文字列・文字リテラルの中身を _ に置き換えたもの（位置はそのまま）を返す。</summary>
        private static string ReadCode(string relativePath, string overrideVariable, string className)
        {
            var path = PathFor(overrideVariable, relativePath);
            Assert.That(File.Exists(path), Is.True, Path.GetFileName(relativePath) + " が見つからない: " + path);
            var source = File.ReadAllText(path);
            Assert.That(source, Is.Not.Empty, Path.GetFileName(relativePath) + " が空: " + path);

            var code = Regex.Replace(
                source,
                @"//[^\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])*'",
                m => m.Value.StartsWith("/", StringComparison.Ordinal)
                    ? Regex.Replace(m.Value, @"[^\r\n]", " ")
                    : m.Value[0] + Regex.Replace(m.Value.Substring(1, m.Value.Length - 2), @"[^\r\n]", "_") + m.Value[m.Value.Length - 1],
                RegexOptions.Singleline);
            Assert.That(code.Length, Is.EqualTo(source.Length), "ハーネス: 置き換えで位置がずれた");
            Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+" + className + @"\b"), Is.True, Path.GetFileName(relativePath) + " に " + className + " クラスが無い: " + path);
            return code;
        }

        /// <summary>空白を詰め（識別子どうしの間は 1 つ残す）、this. を除く。</summary>
        private static string Squash(string code)
        {
            var squashed = Regex.Replace(code, @"\s+", " ").Trim();
            squashed = Regex.Replace(squashed, @" ?([^\w\s]) ?", "$1");
            return Regex.Replace(squashed, @"(?<![\w.])this\.", string.Empty);
        }

        private static int Matching(string code, int open)
        {
            var opener = code[open];
            var closer = opener == '{' ? '}' : opener == '(' ? ')' : ']';
            var depth = 0;
            for (var i = open; i < code.Length; i++)
            {
                if (code[i] == opener)
                {
                    depth++;
                }
                else if (code[i] == closer)
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            Assert.Fail("対応する閉じ括弧が見つからない: " + code.Substring(open, Math.Min(80, code.Length - open)));
            return -1;
        }

        private static readonly Regex Declaration = new Regex(@"(?<![\w.])(?:[A-Za-z_][\w.]*(?:<[^<>;{}()]*>)?(?:\[\])?\??)\s+@?([A-Za-z_]\w*)\s*\(([^()]*)\)\s*(\{|=>)");

        private static readonly HashSet<string> NotTypes = new HashSet<string> { "new", "return", "else", "await", "throw", "case", "in", "is", "as" };

        /// <summary>メソッドの宣言（名前・パラメーターの型と名前・本文）をすべて返す。</summary>
        private static List<MethodInfoInSource> Methods(string code)
        {
            var methods = new List<MethodInfoInSource>();
            foreach (Match match in Declaration.Matches(code))
            {
                var type = match.Value.Substring(0, match.Value.IndexOf(match.Groups[1].Value, StringComparison.Ordinal)).Trim().TrimEnd('@').Trim();
                if (NotTypes.Contains(type) || Regex.IsMatch(match.Groups[1].Value, "^(?:if|while|for|foreach|switch|using|lock|catch)$"))
                {
                    continue;
                }

                var parameters = new List<KeyValuePair<string, string>>();
                var list = match.Groups[2].Value.Trim();
                if (list.Length > 0)
                {
                    foreach (var parameter in list.Split(','))
                    {
                        var parts = Squash(parameter).Split(' ');
                        parameters.Add(new KeyValuePair<string, string>(parts.Length >= 2 ? parts[parts.Length - 2] : string.Empty, parts[parts.Length - 1].TrimStart('@')));
                    }
                }

                var marker = match.Groups[3];
                string body;
                int bodyStart;
                if (marker.Value == "{")
                {
                    var close = Matching(code, marker.Index);
                    bodyStart = marker.Index + 1;
                    body = code.Substring(bodyStart, close - bodyStart);
                }
                else
                {
                    bodyStart = marker.Index + 2;
                    var end = code.IndexOf(';', bodyStart);
                    body = code.Substring(bodyStart, end + 1 - bodyStart);
                }

                methods.Add(new MethodInfoInSource { Name = match.Groups[1].Value, Parameters = parameters, Body = body, BodyStart = bodyStart });
            }

            return methods;
        }

        /// <summary>名前が name のメソッド。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static MethodInfoInSource Method(string code, string name)
        {
            var found = Methods(code).Where(m => m.Name == name).ToList();
            Assert.That(found.Count, Is.EqualTo(1), name + " の宣言がちょうど 1 つ見つからない（" + found.Count + " 個）");
            return found[0];
        }

        private static string MethodBody(string code, string name)
        {
            return Method(code, name).Body;
        }

        /// <summary>位置 index を本文に含むメソッドのうち、いちばん内側のもの。無ければ null。</summary>
        private static MethodInfoInSource EnclosingMethod(string code, int index)
        {
            return Methods(code)
                .Where(m => index >= m.BodyStart && index < m.BodyStart + m.Body.Length)
                .OrderByDescending(m => m.BodyStart)
                .FirstOrDefault();
        }

        /// <summary>直下に宣言された、field に合う型のフィールドの名前。1 つも無ければテストを失敗させる。</summary>
        private static List<string> FieldNames(string code, Regex field, string typeName)
        {
            var names = field.Matches(code).Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.That(names, Is.Not.Empty, typeName + " 型のフィールドが無い");
            return names;
        }

        /// <summary>Squash した本文で、フィールドのどれかを受け手にした「名前.method(」の呼び出しに合う正規表現の文字列。?. も受け付ける。</summary>
        private static string CallOn(List<string> fields, string method)
        {
            var receivers = string.Join("|", fields.Select(Regex.Escape));
            return @"(?<![\w.@])@?(?:" + receivers + @")\??\.@?" + method + @"\(";
        }

        /// <summary>Squash した code の中の「….name(」の呼び出しの引数の並び（Squash 済み）。</summary>
        private static IEnumerable<string> Calls(string code, string name)
        {
            foreach (Match call in new Regex(@"(?<![\w@])@?" + name + @"\(").Matches(code))
            {
                var open = call.Index + call.Length - 1;
                var close = Matching(code, open);
                yield return code.Substring(open + 1, close - open - 1);
            }
        }
    }
}
