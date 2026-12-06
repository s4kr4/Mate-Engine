using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    /// <summary>
    /// IdlePlayer（Assembly-CSharp）が自作の待機の層を写す処理（ApplyLayers）で、アバターの姿勢を 1 フレームに 1 回だけ読み、
    /// 全層をメモリ上で混ぜてから 1 回だけ書くことを、ソースで確かめる。どの層も、ほかの層が書いた姿勢を読み戻さない。
    /// 層を混ぜた値そのものは VrmaClipLoaderBlendPoseTests で確かめる。
    /// asmdef から Assembly-CSharp は参照できず、HumanPoseHandler の読み書きの回数も外から数えられないので、
    /// ソースファイルを読み、コメントと文字列リテラルの中身を除いて調べる。
    /// ApplyLayers から呼ぶ IdlePlayer.cs の中のメソッドは、呼んだ所に本文があるものとして数える。
    /// </summary>
    public class IdlePlayerLayerPoseTests
    {
        private const string IdlePlayerPath = "VRMate/Runtime/IdlePlayer.cs";
        private const string MethodName = "ApplyLayers";

        // テストからの差し替え用。検査の検出力を Runtime のソースを書き換えずに確かめるため、別のソースファイルを指せる
        private const string IdlePlayerOverrideVariable = "VRMATE_TEST_IDLEPLAYER_SOURCE";

        private static readonly string[] PoseAccess = { "GetHumanPose", "SetHumanPose", "ApplyPose" };

        // ---- ループの中 ----

        /// <summary>
        /// 層を写す処理（ApplyLayers）は、層ごとのループ（for・foreach・while・do）の中で、アバターの姿勢を読む GetHumanPose・書く SetHumanPose・
        /// 読み書きする VrmaClipLoader.ApplyPose のどれも呼ばない。
        /// </summary>
        [Test]
        public void ApplyLayers_DoesNotReadOrWriteTheAvatarPoseInsideTheLayerLoop()
        {
            // Arrange
            var source = SourceCode.Read();
            var method = source.Method(MethodName);

            // Act
            var loops = Loops(method.Body).ToList();
            var found = new List<string>();
            foreach (var loop in loops)
            {
                foreach (var name in PoseAccess)
                {
                    var count = source.CountCalls(loop, name);
                    if (count > 0)
                    {
                        found.Add(name + " が " + count + " 回: " + Squash(loop));
                    }
                }
            }

            // Assert
            Assert.That(found, Is.Empty, MethodName + " の層のループの中で、アバターの姿勢を読み書きしている:\n  " + string.Join("\n  ", found));
        }

        // ---- 本文全体 ----

        /// <summary>
        /// 層を写す処理（ApplyLayers）は、アバターの姿勢の読み（GetHumanPose）と書き（SetHumanPose）をそれぞれちょうど 1 か所で行い、
        /// 読み書きを内に持つ VrmaClipLoader.ApplyPose は呼ばない。
        /// </summary>
        [Test]
        public void ApplyLayers_ReadsAndWritesTheAvatarPoseOnceEach()
        {
            // Arrange
            var source = SourceCode.Read();
            var method = source.Method(MethodName);

            // Act
            var reads = source.CountCalls(method.Body, "GetHumanPose");
            var writes = source.CountCalls(method.Body, "SetHumanPose");
            var applies = source.CountCalls(method.Body, "ApplyPose");

            // Assert
            var body = Squash(method.Body);
            Assert.That(applies, Is.EqualTo(0), MethodName + " が ApplyPose を " + applies + " 回呼んでいる:\n  " + body);
            Assert.That(reads, Is.EqualTo(1), MethodName + " の GetHumanPose が 1 回ではない（" + reads + " 回）:\n  " + body);
            Assert.That(writes, Is.EqualTo(1), MethodName + " の SetHumanPose が 1 回ではない（" + writes + " 回）:\n  " + body);
        }

        // ---- ハーネス ----

        private sealed class MethodInSource
        {
            public string Name;
            public string Body;
        }

        /// <summary>コメントを空白に、文字列・文字リテラルの中身を _ に置き換えた（位置はそのまま）IdlePlayer.cs と、その中のメソッド。</summary>
        private sealed class SourceCode
        {
            private static readonly Regex Declaration = new Regex(@"(?<![\w.])(?:[A-Za-z_][\w.]*(?:<[^<>;{}()]*>)?(?:\[\])?\??)\s+@?([A-Za-z_]\w*)\s*\(([^()]*)\)\s*(\{|=>)");

            private static readonly HashSet<string> NotTypes = new HashSet<string> { "new", "return", "else", "await", "throw", "case", "in", "is", "as" };

            private List<MethodInSource> methods;

            public string Code { get; private set; }

            public static SourceCode Read()
            {
                var overridePath = Environment.GetEnvironmentVariable(IdlePlayerOverrideVariable);
                var path = string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, IdlePlayerPath) : overridePath;
                Assert.That(File.Exists(path), Is.True, "IdlePlayer.cs が見つからない: " + path);
                var text = File.ReadAllText(path);
                Assert.That(text, Is.Not.Empty, "IdlePlayer.cs が空: " + path);

                var code = Regex.Replace(
                    text,
                    @"//[^\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])*'",
                    m => m.Value.StartsWith("/", StringComparison.Ordinal)
                        ? Regex.Replace(m.Value, @"[^\r\n]", " ")
                        : m.Value[0] + Regex.Replace(m.Value.Substring(1, m.Value.Length - 2), @"[^\r\n]", "_") + m.Value[m.Value.Length - 1],
                    RegexOptions.Singleline);
                Assert.That(code.Length, Is.EqualTo(text.Length), "ハーネス: 置き換えで位置がずれた");
                Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+IdlePlayer\b"), Is.True, "IdlePlayer.cs に IdlePlayer クラスが無い: " + path);

                var source = new SourceCode { Code = code };
                source.methods = source.ParseMethods();
                Assert.That(source.methods, Is.Not.Empty, "ハーネス: IdlePlayer.cs からメソッドを 1 つも取り出せない");
                return source;
            }

            /// <summary>名前が name のメソッド。ちょうど 1 つで、本文が空でなければ返し、そうでなければテストを失敗させる。</summary>
            public MethodInSource Method(string name)
            {
                var found = methods.Where(m => m.Name == name).ToList();
                Assert.That(found.Count, Is.EqualTo(1), "IdlePlayer.cs に " + name + " の宣言がちょうど 1 つ見つからない（" + found.Count + " 個）");
                Assert.That(found[0].Body.Trim(), Is.Not.Empty, "ハーネス: " + name + " の本文を取り出せない（0 文字）");
                return found[0];
            }

            /// <summary>
            /// code の中の「name(」の呼び出しの数。code から呼ぶ IdlePlayer.cs のメソッドの本文の中の数も、呼んだ回数だけ足す
            /// （同じメソッドを入れ子で呼び直すものは 1 段で止める）。
            /// </summary>
            public int CountCalls(string code, string name)
            {
                return CountCalls(code, name, new HashSet<string>());
            }

            private int CountCalls(string code, string name, HashSet<string> visiting)
            {
                var count = Regex.Matches(code, @"(?<![\w@])@?" + Regex.Escape(name) + @"\s*\(").Count;
                foreach (var helper in methods.Select(m => m.Name).Distinct())
                {
                    if (helper == name || visiting.Contains(helper))
                    {
                        continue;
                    }

                    var calls = Regex.Matches(code, @"(?:(?<![\w.@])|(?<=(?<![\w.@])this\s*\.\s*))@?" + Regex.Escape(helper) + @"\s*\(").Count;
                    if (calls == 0)
                    {
                        continue;
                    }

                    visiting.Add(helper);
                    var inside = methods.Where(m => m.Name == helper).Sum(m => CountCalls(m.Body, name, visiting));
                    visiting.Remove(helper);
                    count += calls * inside;
                }

                return count;
            }

            private List<MethodInSource> ParseMethods()
            {
                var found = new List<MethodInSource>();
                foreach (Match match in Declaration.Matches(Code))
                {
                    var type = match.Value.Substring(0, match.Value.IndexOf(match.Groups[1].Value, StringComparison.Ordinal)).Trim().TrimEnd('@').Trim();
                    if (NotTypes.Contains(type) || Regex.IsMatch(match.Groups[1].Value, "^(?:if|while|for|foreach|switch|using|lock|catch)$"))
                    {
                        continue;
                    }

                    var marker = match.Groups[3];
                    string body;
                    if (marker.Value == "{")
                    {
                        var close = Matching(Code, marker.Index);
                        body = Code.Substring(marker.Index + 1, close - marker.Index - 1);
                    }
                    else
                    {
                        var start = marker.Index + 2;
                        var end = Code.IndexOf(';', start);
                        body = Code.Substring(start, end + 1 - start);
                    }

                    found.Add(new MethodInSource { Name = match.Groups[1].Value, Body = body });
                }

                return found;
            }
        }

        /// <summary>
        /// 本文の中のループ（for・foreach・while の条件と本体、do の本体と条件）を、1 つずつ文字列で返す。
        /// 本体が { } で囲まれていないときは、次の文の終わり（括弧の外の ;）までを本体とする。
        /// </summary>
        private static IEnumerable<string> Loops(string body)
        {
            foreach (Match keyword in Regex.Matches(body, @"(?<![\w.@])(for|foreach|while)\s*\("))
            {
                var open = keyword.Index + keyword.Length - 1;
                var close = Matching(body, open);
                var end = StatementEnd(body, close + 1);
                yield return body.Substring(keyword.Index, end + 1 - keyword.Index);
            }

            foreach (Match keyword in Regex.Matches(body, @"(?<![\w.@])do(?!\w)"))
            {
                var end = StatementEnd(body, keyword.Index + keyword.Length);
                var condition = Regex.Match(body.Substring(end + 1), @"^\s*while\s*\(");
                if (condition.Success)
                {
                    end = Matching(body, end + 1 + condition.Index + condition.Length - 1);
                }

                yield return body.Substring(keyword.Index, end + 1 - keyword.Index);
            }
        }

        /// <summary>from から始まる文の最後の文字の位置。{ } の文なら閉じ括弧、それ以外は括弧の外の ;。</summary>
        private static int StatementEnd(string code, int from)
        {
            var i = from;
            while (i < code.Length && char.IsWhiteSpace(code[i]))
            {
                i++;
            }

            Assert.That(i, Is.LessThan(code.Length), "ハーネス: ループの本体が見つからない");
            if (code[i] == '{')
            {
                return Matching(code, i);
            }

            var depth = 0;
            for (; i < code.Length; i++)
            {
                var c = code[i];
                if (c == '(' || c == '{' || c == '[')
                {
                    depth++;
                }
                else if (c == ')' || c == '}' || c == ']')
                {
                    depth--;
                }
                else if (c == ';' && depth == 0)
                {
                    return i;
                }
            }

            Assert.Fail("ハーネス: ループの本体の文の終わり（;）が見つからない: " + Squash(code.Substring(from)));
            return -1;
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

            Assert.Fail("ハーネス: 対応する閉じ括弧が見つからない: " + code.Substring(open, Math.Min(80, code.Length - open)));
            return -1;
        }

        private static string Squash(string code)
        {
            return Regex.Replace(code, @"\s+", " ").Trim();
        }
    }
}
