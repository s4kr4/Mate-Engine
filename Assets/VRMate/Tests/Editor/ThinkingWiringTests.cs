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
    /// 考え中の知らせを Runtime（Assembly-CSharp）の部品がつないでいることを、ソースで確かめる。
    /// BrainLink は thinking の on・off を SpeechPlayer に渡し、SpeechPlayer は ThinkingState を持って、say の再生開始（返事の文を
    /// TextAppended で知らせた後）・cancel・切断を渡す。IdlePlayer は Think/ を読んで IdleSequence の 3 つ目の一覧にし、
    /// 毎フレーム考え中かどうかを渡す。WalkPlayer は考え中を歩けない条件か話している条件に入れる。
    /// 考え中かどうかの判断・吹き出し・姿勢・歩きの振る舞いは Core が受け持ち、ThinkingStateTests などで確かめる。
    /// asmdef から Assembly-CSharp は参照できないので、ソースファイルを読み、コメントと文字列リテラルの中身を除いて調べる。
    /// </summary>
    public class ThinkingWiringTests
    {
        private const string BrainLinkPath = "VRMate/Runtime/BrainLink.cs";
        private const string SpeechPlayerPath = "VRMate/Runtime/SpeechPlayer.cs";
        private const string IdlePlayerPath = "VRMate/Runtime/IdlePlayer.cs";
        private const string WalkPlayerPath = "VRMate/Runtime/WalkPlayer.cs";

        // テストからの差し替え用。検査の検出力を Runtime のソースを書き換えずに確かめるため、別のソースファイルを指せる
        private const string BrainLinkOverrideVariable = "VRMATE_TEST_BRAINLINK_SOURCE";
        private const string SpeechPlayerOverrideVariable = "VRMATE_TEST_SPEECHPLAYER_SOURCE";
        private const string IdlePlayerOverrideVariable = "VRMATE_TEST_IDLEPLAYER_SOURCE";
        private const string WalkPlayerOverrideVariable = "VRMATE_TEST_WALKPLAYER_SOURCE";

        private static readonly Regex ThinkingStateField = new Regex(@"(?<![\w.])(?:VRMate\s*\.\s*)?ThinkingState\s+@?([A-Za-z_]\w*)\s*[;=]");
        private static readonly Regex IsThinkingRead = new Regex(@"(?<![\w@])@?IsThinking(?!\w)");

        // ---- BrainLink ----

        /// <summary>BrainLink は thinking を受けると、その on・off（IsOn）を OnThinking に渡す。</summary>
        [Test]
        public void BrainLink_HandleMessage_PassesThinkingOnOffToOnThinking()
        {
            var code = ReadCode(BrainLinkPath, BrainLinkOverrideVariable, "BrainLink");
            var body = Squash(MethodBody(code, "HandleMessage"));

            Assert.That(Regex.IsMatch(body, @"(?<![\w.])(?:VRMate\.)?ThinkingMessage(?!\w)"), Is.True, "HandleMessage が ThinkingMessage を扱っていない:\n  " + body);
            var passes = Calls(body, "OnThinking").Any(arguments => Regex.IsMatch(arguments, @"(?<![\w@])@?IsOn(?!\w)"));
            Assert.That(passes, Is.True, "HandleMessage に、ThinkingMessage の IsOn を渡す「OnThinking(….IsOn)」が無い:\n  " + body);
        }

        // ---- SpeechPlayer ----

        /// <summary>SpeechPlayer は ThinkingState を持ち、OnThinking(bool) で受けた on・off をそのまま ThinkingState の OnThinking に渡す。</summary>
        [Test]
        public void SpeechPlayer_OnThinking_PassesValueToThinkingState()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var fields = ThinkingStateFields(code);
            var method = Method(code, "OnThinking");
            Assert.That(method.Parameters.Count, Is.EqualTo(1), "OnThinking のパラメーターが 1 つではない");
            Assert.That(method.Parameters[0].Key, Is.EqualTo("bool"), "OnThinking のパラメーターが bool ではない");

            var body = Squash(method.Body);
            var call = new Regex(CallOn(fields, "OnThinking") + @"@?" + Regex.Escape(method.Parameters[0].Value) + @"\)");
            Assert.That(call.IsMatch(body), Is.True, "OnThinking の本文に「" + fields[0] + ".OnThinking(" + method.Parameters[0].Value + ")」が無い:\n  " + body);
        }

        /// <summary>SpeechPlayer の cancel と切断（OnCancel・OnDisconnected）は、ThinkingState の OnCancel・OnDisconnected を呼んで考え中を終える。</summary>
        [TestCase("OnCancel")]
        [TestCase("OnDisconnected")]
        public void SpeechPlayer_CancelAndDisconnect_EndThinking(string name)
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var fields = ThinkingStateFields(code);
            var body = Squash(MethodBody(code, name));

            var call = new Regex(CallOn(fields, name) + @"\)");
            Assert.That(call.IsMatch(body), Is.True, name + " の本文に「" + fields[0] + "." + name + "()」が無い:\n  " + body);
        }

        /// <summary>
        /// SpeechPlayer は say の再生開始で ThinkingState の OnSayStarted を呼ぶ。呼ぶのは、同じメソッドの中で返事の文を TextAppended で知らせた後だけ
        /// （考え中の吹き出しを返事に書き換えてから考え中を終える。音声の再生開始 PlayAudio は文より先に来るので、そこでは終えない）。
        /// </summary>
        [Test]
        public void SpeechPlayer_EndsThinkingAtSayStart_OnlyAfterRaisingTextAppended()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var fields = ThinkingStateFields(code);
            var calls = new Regex(CallOn(fields, "OnSayStarted", squashed: false)).Matches(code).Cast<Match>().ToList();
            Assert.That(calls, Is.Not.Empty, "SpeechPlayer に「" + fields[0] + ".OnSayStarted()」の呼び出しが無い");

            foreach (var call in calls)
            {
                var method = EnclosingMethod(code, call.Index);
                Assert.That(method, Is.Not.Null, "OnSayStarted() の呼び出しを含むメソッドが見つからない");
                var before = code.Substring(method.BodyStart, call.Index - method.BodyStart);
                Assert.That(Regex.IsMatch(before, @"(?<![\w@])@?TextAppended(?!\w)"), Is.True,
                    method.Name + " の中で、TextAppended を知らせる前に OnSayStarted() を呼んでいる:\n  " + Squash(code.Substring(method.BodyStart, call.Index + call.Length - method.BodyStart)));
            }
        }

        /// <summary>SpeechPlayer は、考え中かどうかを読み取り専用の public bool IsThinking で出し、ThinkingState の IsThinking を返す。</summary>
        [Test]
        public void SpeechPlayer_ExposesIsThinkingOfThinkingState()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var fields = ThinkingStateFields(code);
            var declaration = Regex.Match(code, @"(?<![\w.])bool\s+IsThinking\s*(\{|=>)");
            Assert.That(declaration.Success, Is.True, "SpeechPlayer.cs に bool IsThinking の宣言が無い");
            var end = declaration.Groups[1].Value == "{" ? Matching(code, declaration.Groups[1].Index) : code.IndexOf(';', declaration.Index);
            var accessor = Squash(code.Substring(declaration.Index, end + 1 - declaration.Index));
            var reads = new Regex(@"(?<![\w.@])@?(?:" + string.Join("|", fields.Select(Regex.Escape)) + @")\??\.IsThinking(?!\w)");
            Assert.That(reads.IsMatch(accessor), Is.True, "IsThinking が「" + fields[0] + ".IsThinking」を返していない:\n  " + accessor);

            var type = Type.GetType("VRMate.SpeechPlayer, Assembly-CSharp");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に VRMate.SpeechPlayer が無い");
            var property = type.GetProperty("IsThinking", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(property, Is.Not.Null, "SpeechPlayer に public な IsThinking が無い");
            Assert.That(property.PropertyType, Is.EqualTo(typeof(bool)), "IsThinking が bool ではない");
            Assert.That(property.GetGetMethod(), Is.Not.Null, "IsThinking を外から読めない");
            Assert.That(property.GetSetMethod(), Is.Null, "IsThinking を外から書ける");
        }

        /// <summary>
        /// SpeechPlayer は public な event Action&lt;bool&gt; ThinkingChanged を持ち、その add・remove が受けたハンドラーを
        /// ThinkingState の Changed へそのまま付け外しする（考え中の変化が ChatBot に届く）。
        /// </summary>
        [Test]
        public void SpeechPlayer_ThinkingChanged_AddsAndRemovesHandlersOnThinkingStateChanged()
        {
            var code = ReadCode(SpeechPlayerPath, SpeechPlayerOverrideVariable, "SpeechPlayer");
            var fields = ThinkingStateFields(code);
            var declarations = Regex.Matches(code, @"(?<![\w.])public\s+event\s+(?:System\s*\.\s*)?Action\s*<\s*bool\s*>\s+ThinkingChanged\s*\{").Cast<Match>().ToList();
            Assert.That(declarations.Count, Is.EqualTo(1), "SpeechPlayer.cs に add・remove を持つ「public event Action<bool> ThinkingChanged { … }」がちょうど 1 つ無い");

            var open = declarations[0].Index + declarations[0].Length - 1;
            var accessors = Squash(code.Substring(open, Matching(code, open) + 1 - open));
            var receivers = string.Join("|", fields.Select(Regex.Escape));
            foreach (var pair in new[] { new KeyValuePair<string, string>("add", @"\+="), new KeyValuePair<string, string>("remove", "-=") })
            {
                var accessor = new Regex(@"(?<![\w@])" + pair.Key + @"(?:\{(?:@?(?:" + receivers + @"))\.Changed" + pair.Value + @"value;\}|=>(?:@?(?:" + receivers + @"))\.Changed" + pair.Value + @"value;)");
                Assert.That(accessor.IsMatch(accessors), Is.True, "ThinkingChanged の " + pair.Key + " が「" + fields[0] + ".Changed " + pair.Value.Replace("\\", string.Empty) + " value;」だけではない:\n  " + accessors);
            }
        }

        // ---- IdlePlayer ----

        /// <summary>IdlePlayer は毎フレーム（LateUpdate）、SpeechPlayer の IsThinking を読んで IdleSequence の SetThinking に渡す。</summary>
        [Test]
        public void IdlePlayer_LateUpdate_PassesIsThinkingToSetThinking()
        {
            var code = ReadCode(IdlePlayerPath, IdlePlayerOverrideVariable, "IdlePlayer");
            var body = Squash(MethodBody(code, "LateUpdate"));

            var passes = Calls(body, "SetThinking").Any(arguments => ReadsThroughLocal(body, arguments, IsThinkingRead));
            Assert.That(passes, Is.True, "LateUpdate に、IsThinking を読む式を渡す「sequence.SetThinking(…)」が無い:\n  " + body);
        }

        /// <summary>IdlePlayer は Think フォルダを読み、IdleSequence の SetClips に通常・話す間用・考え中用の 3 つの一覧を渡す。</summary>
        [Test]
        public void IdlePlayer_ReadsThinkFolderAndGivesThreeListsToSetClips()
        {
            var path = PathFor(IdlePlayerOverrideVariable, IdlePlayerPath);
            ReadCode(IdlePlayerPath, IdlePlayerOverrideVariable, "IdlePlayer");
            var withLiterals = StripComments(File.ReadAllText(path));
            Assert.That(Regex.IsMatch(withLiterals, "\"Think\""), Is.True, "IdlePlayer.cs のコードに考え中用のフォルダ名「\"Think\"」が無い");

            var code = Squash(ReadCode(IdlePlayerPath, IdlePlayerOverrideVariable, "IdlePlayer"));
            var setClips = Calls(code, "SetClips").ToList();
            Assert.That(setClips, Is.Not.Empty, "IdlePlayer に SetClips の呼び出しが無い");
            foreach (var arguments in setClips)
            {
                Assert.That(SplitArguments(arguments).Count, Is.EqualTo(3), "SetClips に 3 つの一覧を渡していない: SetClips(" + arguments + ")");
            }
        }

        // ---- WalkPlayer ----

        /// <summary>WalkPlayer は、SpeechPlayer の IsThinking を、歩けるか（CanWalk か WalkInput の 1 つ目）か話しているか（WalkInput の 2 つ目）の判断に入れる。</summary>
        [Test]
        public void WalkPlayer_TreatsThinkingAsNotWalkableOrAsTalking()
        {
            var code = ReadCode(WalkPlayerPath, WalkPlayerOverrideVariable, "WalkPlayer");
            var canWalk = Squash(MethodBody(code, "CanWalk"));
            var lateUpdate = Squash(MethodBody(code, "LateUpdate"));

            var inputs = Regex.Matches(lateUpdate, @"(?<![\w.@])new (?:VRMate\.)?WalkInput\(").Cast<Match>().ToList();
            Assert.That(inputs.Count, Is.EqualTo(1), "LateUpdate に「new WalkInput(」がちょうど 1 つ無い:\n  " + lateUpdate);
            var open = inputs[0].Index + inputs[0].Length - 1;
            var arguments = SplitArguments(lateUpdate.Substring(open + 1, Matching(lateUpdate, open) - open - 1));
            Assert.That(arguments.Count, Is.GreaterThanOrEqualTo(2), "WalkInput の引数が 2 つ未満");

            var viaCanWalk = IsThinkingRead.IsMatch(canWalk);
            var viaArguments = arguments.Take(2).Any(argument => ReadsThroughLocal(lateUpdate, argument, IsThinkingRead));
            Assert.That(viaCanWalk || viaArguments, Is.True, "IsThinking を CanWalk にも、WalkInput の 1 つ目・2 つ目の引数にも入れていない:\n  CanWalk: " + canWalk + "\n  WalkInput(" + string.Join(", ", arguments) + ")");
        }

        // ---- ハーネス ----

        private sealed class MethodInfoInSource
        {
            public string Name;
            public List<KeyValuePair<string, string>> Parameters;
            public string Body;
            public int BodyStart;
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

        /// <summary>コメントだけを空白にする（文字列・文字リテラルは残す）。</summary>
        private static string StripComments(string source)
        {
            return Regex.Replace(
                source,
                @"//[^\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])*'",
                m => m.Value.StartsWith("/", StringComparison.Ordinal) ? new string(' ', m.Length) : m.Value,
                RegexOptions.Singleline);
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

        /// <summary>メソッドの宣言（戻り値の型・名前・パラメーター・本文）をすべて返す。</summary>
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

        /// <summary>直下に宣言された ThinkingState 型のフィールドの名前。1 つも無ければテストを失敗させる。</summary>
        private static List<string> ThinkingStateFields(string code)
        {
            var names = ThinkingStateField.Matches(code).Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.That(names, Is.Not.Empty, "ThinkingState 型のフィールドが無い");
            return names;
        }

        /// <summary>フィールドのどれかを受け手にした「名前.method(」の呼び出しに合う正規表現の文字列。?. も受け付ける。</summary>
        private static string CallOn(List<string> fields, string method, bool squashed = true)
        {
            var receivers = string.Join("|", fields.Select(Regex.Escape));
            var space = squashed ? string.Empty : @"\s*";
            return @"(?<![\w.@])@?(?:" + receivers + @")" + space + @"\??" + space + @"\." + space + "@?" + method + space + @"\(" + space;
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

        /// <summary>引数 argument が value を読む式か。1 つの名前なら、同じ本文 body でその名前を value を読む式から初期化したローカル変数（var か bool）でもよい。</summary>
        private static bool ReadsThroughLocal(string body, string argument, Regex value)
        {
            var expression = Regex.Replace(argument, @"^@?[A-Za-z_]\w*:(?!:)", string.Empty);
            if (value.IsMatch(expression))
            {
                return true;
            }

            var local = Regex.Match(expression, @"^@?([A-Za-z_]\w*)$");
            if (!local.Success)
            {
                return false;
            }

            var declaration = new Regex(@"(?<![\w.@])(?:bool|var) ?@?" + Regex.Escape(local.Groups[1].Value) + @"=([^;]*);");
            return declaration.Matches(body).Cast<Match>().Any(m => value.IsMatch(m.Groups[1].Value));
        }

        /// <summary>Squash した引数の並び arguments を、( ) { } [ ] の外にある , で分ける。</summary>
        private static List<string> SplitArguments(string arguments)
        {
            var parts = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < arguments.Length; i++)
            {
                var c = arguments[i];
                if (c == '(' || c == '{' || c == '[')
                {
                    depth++;
                }
                else if (c == ')' || c == '}' || c == ']')
                {
                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    parts.Add(arguments.Substring(start, i - start));
                    start = i + 1;
                }
            }

            if (arguments.Length > 0)
            {
                parts.Add(arguments.Substring(start));
            }

            return parts;
        }
    }
}
