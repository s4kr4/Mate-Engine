using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）が、SpeechPlayer の ToolsReported で届いたツールのタグを返事の吹き出しに渡していることをソースで確かめる。
    /// ChatBot は TextAppended を購読するのと同じメソッドで ToolsReported を購読し、OnDestroy で解除する。ハンドラーは
    /// タグ（ToolMarks.Tags(calls)）を作り、ChatPanelAutoOpen でパネルを開いてから、ReplyBubbleWriter の SetTags(connection, turn, タグ) に渡す。
    /// タグの中身は ToolMarksTests、吹き出しへの付け方は ReplyBubbleWriterMarksTests、吹き出しの部品は ChatBotToolTagsTests で確かめる。
    /// asmdef から Assembly-CSharp は参照できないので、ソースファイルを読み、コメントと文字列リテラルの中身を除いて調べる。
    /// 空白・改行・this. の違いは同じ形として扱う。
    /// </summary>
    public class ChatBotToolMarksTests
    {
        private const string RelativePath = "LLMUnity/Samples/ChatBot/ChatBot.cs";

        // テストからの差し替え用。検査の検出力を ChatBot.cs を書き換えずに確かめるため、別のソースファイルを指せる
        private const string SourceOverrideVariable = "VRMATE_TEST_CHATBOT_SOURCE";

        private static readonly Regex WriterField = new Regex(@"(?<![\w.])ReplyBubbleWriter\s*<\s*Bubble\s*>\s+@?([A-Za-z_]\w*)\s*[;=]");
        private static readonly Regex AutoOpenField = new Regex(@"(?<![\w.])(?:VRMate\s*\.\s*)?ChatPanelAutoOpen\s+@?([A-Za-z_]\w*)\s*[;=]");
        private static readonly Regex TextAppendedSubscription = new Regex(@"(?<![\w@])@?TextAppended\+=@?OnSpeechTextAppended;");
        private static readonly Regex ToolsReportedSubscription = new Regex(@"(?<![\w@])@?ToolsReported\+=@?([A-Za-z_]\w*);");

        /// <summary>ChatBot は、TextAppended に OnSpeechTextAppended を購読するのと同じメソッドで、SpeechPlayer の ToolsReported を購読する。</summary>
        [Test]
        public void ChatBot_SubscribesToolsReportedWhereItSubscribesTextAppended()
        {
            var chatBot = ClassBody(ReadSource(), "ChatBot");

            var subscriber = TextAppendedSubscriber(chatBot);
            Assert.That(ToolsReportedSubscription.IsMatch(subscriber.Value), Is.True, subscriber.Key + " に「ToolsReported += ハンドラー;」が無い:\n  " + subscriber.Value);
        }

        /// <summary>OnDestroy は、ToolsReported に購読したハンドラーを解除する。</summary>
        [Test]
        public void OnDestroy_UnsubscribesToolsReported()
        {
            var chatBot = ClassBody(ReadSource(), "ChatBot");
            var handler = ToolsHandlerName(chatBot);
            var onDestroy = Squash(FindVoidMethod(chatBot, "OnDestroy").Body.Text);

            var unsubscribe = new Regex(@"(?<![\w@])@?ToolsReported-=@?" + Regex.Escape(handler) + ";");
            Assert.That(unsubscribe.IsMatch(onDestroy), Is.True, "OnDestroy の本文に「ToolsReported -= " + handler + ";」が無い:\n  " + onDestroy);
        }

        /// <summary>
        /// ToolsReported のハンドラーは connection・turn・calls の 3 つを受ける void メソッドで、ToolMarks.Tags(calls) で作ったタグを
        /// ReplyBubbleWriter の SetTags(connection, turn, タグ) に渡し、それより前に ChatPanelAutoOpen でパネルを開く（autoOpen のメソッドを呼ぶ）。
        /// タグは、Tags の呼び出しをそのまま渡しても、Tags の結果で初期化したローカル変数を渡してもよい。どちらの呼び出しも条件の中にあってよい。
        /// タグが 1 件以上のときだけパネルを開くことは、ChatBotToolTagsTests で実際の場面を作って確かめる。
        /// </summary>
        [Test]
        public void ToolsHandler_OpensPanelThenCallsSetTagsWithTagsOfCalls()
        {
            var chatBot = ClassBody(ReadSource(), "ChatBot");
            var writers = Names(chatBot, WriterField);
            Assert.That(writers, Is.Not.Empty, "ChatBot に ReplyBubbleWriter<Bubble> 型のフィールドが無い");
            var autoOpens = Names(chatBot, AutoOpenField);
            Assert.That(autoOpens, Is.Not.Empty, "ChatBot に ChatPanelAutoOpen 型のフィールドが無い");
            var handler = ToolsHandlerName(chatBot);
            var method = FindVoidMethod(chatBot, handler);
            Assert.That(method.ParameterNames.Count, Is.EqualTo(3), handler + " のパラメーターが 3 つではない");
            var body = Squash(method.Body.Text);
            var connection = method.ParameterNames[0];
            var turn = method.ParameterNames[1];
            var calls = method.ParameterNames[2];
            var tagsOf = new Regex(@"^(?:global::)?(?:VRMate\.)?ToolMarks\.Tags\((?:@?calls:)?@?" + Regex.Escape(calls) + @"\)$");

            var setTags = AllCalls(body, new Regex(CallOn(writers, "SetTags")))
                .FirstOrDefault(call => PassesReplyAndTags(body, call.Value, connection, turn, tagsOf));
            Assert.That(setTags.Value, Is.Not.Null, handler + " の本文に「" + writers[0] + ".SetTags(" + connection + ", " + turn + ", ToolMarks.Tags(" + calls + "))」が無い:\n  " + body);

            var open = new Regex(@"(?<![\w.@])@?(?:" + string.Join("|", autoOpens.Select(Regex.Escape)) + @")\??\.@?[A-Za-z_]\w*\(").Match(body);
            Assert.That(open.Success, Is.True, handler + " の本文で " + autoOpens[0] + " のメソッドを呼んでいない（パネルを開いていない）:\n  " + body);
            Assert.That(open.Index, Is.LessThan(setTags.Key), "パネルを開く呼び出しが SetTags より後にある:\n  " + body);
        }

        // ---- ハーネス ----

        /// <summary>ソースの一部（本文など）と、ソース全体の中での開始位置。</summary>
        private sealed class Span
        {
            public Span(string text, int start)
            {
                Text = text;
                Start = start;
            }

            public string Text { get; }

            public int Start { get; }
        }

        /// <summary>見つけたメソッドのパラメーター名の並びと本文（式本体なら式）。</summary>
        private sealed class Method
        {
            public Method(List<string> parameterNames, Span body)
            {
                ParameterNames = parameterNames;
                Body = body;
            }

            public List<string> ParameterNames { get; }

            public Span Body { get; }
        }

        /// <summary>ToolsReported に購読しているハンドラーの名前。見つからなければテストを失敗させる。</summary>
        private static string ToolsHandlerName(Span chatBot)
        {
            var subscriber = TextAppendedSubscriber(chatBot);
            var subscription = ToolsReportedSubscription.Match(subscriber.Value);
            Assert.That(subscription.Success, Is.True, subscriber.Key + " に「ToolsReported += ハンドラー;」が無い:\n  " + subscriber.Value);
            return subscription.Groups[1].Value;
        }

        /// <summary>「TextAppended += OnSpeechTextAppended」を含む ChatBot の直下の void メソッドの名前と Squash した本文。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static KeyValuePair<string, string> TextAppendedSubscriber(Span chatBot)
        {
            var declaration = new Regex(@"(?<![\w.])void\s+@?([A-Za-z_]\w*)\s*\(");
            var names = declaration.Matches(chatBot.Text).Cast<Match>()
                .Where(m => Depth(chatBot, chatBot.Start + m.Index) == 0)
                .Select(m => m.Groups[1].Value)
                .ToList();
            var subscribers = names.Distinct()
                .Where(name => names.Count(n => n == name) == 1)
                .Select(name => new KeyValuePair<string, string>(name, Squash(FindVoidMethod(chatBot, name).Body.Text)))
                .Where(m => TextAppendedSubscription.IsMatch(m.Value))
                .ToList();
            Assert.That(subscribers.Count, Is.EqualTo(1), "ChatBot に「TextAppended += OnSpeechTextAppended」を含むメソッドがちょうど 1 つ見つからない");
            return subscribers[0];
        }

        /// <summary>SetTags の引数の並び arguments が、connection・turn・タグ（tagsOf に合う式か、それで初期化したローカル変数）か。名前付き引数は名前で対応させる。</summary>
        private static bool PassesReplyAndTags(string body, string arguments, string connection, string turn, Regex tagsOf)
        {
            var parameterNames = new[] { "connection", "turn", "tags" };
            var parts = SplitArguments(arguments);
            if (parts.Count != parameterNames.Length)
            {
                return false;
            }

            var values = new string[parameterNames.Length];
            for (var i = 0; i < parts.Count; i++)
            {
                var named = Regex.Match(parts[i], @"^@?([A-Za-z_]\w*):(?!:)(.*)$");
                var position = named.Success ? System.Array.IndexOf(parameterNames, named.Groups[1].Value) : i;
                if (position < 0 || values[position] != null)
                {
                    return false;
                }

                values[position] = named.Success ? named.Groups[2].Value : parts[i];
            }

            return Regex.IsMatch(values[0], "^@?" + Regex.Escape(connection) + "$")
                && Regex.IsMatch(values[1], "^@?" + Regex.Escape(turn) + "$")
                && ArgumentReads(body, values[2], tagsOf);
        }

        /// <summary>引数の値 argument（Squash 済み）が value に合う式か。値が 1 つの名前なら、同じ本文 body で value に合う式から初期化したローカル変数（var か IReadOnlyList&lt;ToolTag&gt;）でもよい。</summary>
        private static bool ArgumentReads(string body, string argument, Regex value)
        {
            if (value.IsMatch(argument))
            {
                return true;
            }

            var local = Regex.Match(argument, @"^@?([A-Za-z_]\w*)$");
            if (!local.Success)
            {
                return false;
            }

            var declaration = new Regex(@"(?<![\w.@])(?:var|(?:System\.Collections\.Generic\.)?IReadOnlyList<(?:VRMate\.)?ToolTag>) ?@?" + Regex.Escape(local.Groups[1].Value) + @"=([^;]*);");
            return declaration.Matches(body).Cast<Match>().Any(m => value.IsMatch(m.Groups[1].Value));
        }

        /// <summary>Squash した本文 body で、regex（「受け手.method(」）に合う呼び出しすべての位置と引数の並び。</summary>
        private static List<KeyValuePair<int, string>> AllCalls(string body, Regex regex)
        {
            var calls = new List<KeyValuePair<int, string>>();
            foreach (Match call in regex.Matches(body))
            {
                var open = call.Index + call.Length - 1;
                var close = Matching(body, open);
                calls.Add(new KeyValuePair<int, string>(call.Index, body.Substring(open + 1, close - open - 1)));
            }

            return calls;
        }

        /// <summary>Squash した本文で、フィールドのどれかを受け手にした「名前.method(」の呼び出しに合う正規表現の文字列。?. も受け付ける。</summary>
        private static string CallOn(List<string> fields, string method)
        {
            var receivers = string.Join("|", fields.Select(Regex.Escape));
            return @"(?<![\w.@])@?(?:" + receivers + @")\??\.@?" + method + @"\(";
        }

        /// <summary>scope の直下に宣言された、field に合う型のフィールドの名前。</summary>
        private static List<string> Names(Span scope, Regex field)
        {
            return field.Matches(scope.Text).Cast<Match>()
                .Where(m => Depth(scope, scope.Start + m.Index) == 0)
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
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

            parts.Add(arguments.Substring(start));
            return parts;
        }

        private static string ReadSource()
        {
            var overridePath = System.Environment.GetEnvironmentVariable(SourceOverrideVariable);
            var path = string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, RelativePath) : overridePath;
            Assert.That(File.Exists(path), Is.True, "ChatBot.cs が見つからない: " + path);
            var source = File.ReadAllText(path);
            Assert.That(source, Is.Not.Empty, "ChatBot.cs が空: " + path);

            var code = MaskCommentsAndLiterals(source);
            Assert.That(code.Length, Is.EqualTo(source.Length), "ハーネス: 置き換えで位置がずれた");
            Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+ChatBot\b"), Is.True, "ChatBot.cs に ChatBot クラスが無い: " + path);
            return code;
        }

        /// <summary>コメントを空白に、文字列・文字リテラルの中身を _ に置き換える。長さと改行の位置は変えない。</summary>
        private static string MaskCommentsAndLiterals(string source)
        {
            var result = new StringBuilder(source.Length);
            var i = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                    {
                        result.Append(source[i] == '\r' ? '\r' : ' ');
                        i++;
                    }

                    continue;
                }

                if (c == '/' && next == '*')
                {
                    var end = source.IndexOf("*/", i + 2, System.StringComparison.Ordinal);
                    end = end < 0 ? source.Length : end + 2;
                    for (; i < end; i++)
                    {
                        result.Append(source[i] == '\n' || source[i] == '\r' ? source[i] : ' ');
                    }

                    continue;
                }

                var verbatim = (c == '@' && next == '"') || (c == '@' && next == '$' && i + 2 < source.Length && source[i + 2] == '"');
                if (verbatim)
                {
                    while (source[i] != '"')
                    {
                        result.Append(source[i]);
                        i++;
                    }

                    result.Append('"');
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                        {
                            result.Append("__");
                            i += 2;
                            continue;
                        }

                        if (source[i] == '"')
                        {
                            result.Append('"');
                            i++;
                            break;
                        }

                        result.Append(source[i] == '\n' || source[i] == '\r' ? source[i] : '_');
                        i++;
                    }

                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    result.Append(c);
                    i++;
                    while (i < source.Length && source[i] != c && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            result.Append("__");
                            i += 2;
                            continue;
                        }

                        result.Append('_');
                        i++;
                    }

                    if (i < source.Length && source[i] == c)
                    {
                        result.Append(c);
                        i++;
                    }

                    continue;
                }

                result.Append(c);
                i++;
            }

            return result.ToString();
        }

        /// <summary>空白を詰め（識別子どうしの間は 1 つ残す）、this. を除く。</summary>
        private static string Squash(string code)
        {
            var squashed = Regex.Replace(code, @"\s+", " ").Trim();
            squashed = Regex.Replace(squashed, @" ?([^\w\s]) ?", "$1");
            return Regex.Replace(squashed, @"(?<![\w.])this\.", string.Empty);
        }

        /// <summary>code[open] の開き括弧に対応する閉じ括弧の位置。見つからなければテストを失敗させる。</summary>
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

            Assert.Fail("対応する閉じ括弧が見つからない: " + code.Substring(open, System.Math.Min(80, code.Length - open)));
            return -1;
        }

        /// <summary>ソース全体での位置 index の、scope の本文の中での { } の深さ。</summary>
        private static int Depth(Span scope, int index)
        {
            var depth = 0;
            for (var i = scope.Start; i < index; i++)
            {
                var c = scope.Text[i - scope.Start];
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                }
            }

            return depth;
        }

        /// <summary>class name の本文（{ と } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static Span ClassBody(string code, string name)
        {
            var matches = new Regex(@"(?<![\w.])class\s+" + name + @"\b[^{;]*\{").Matches(code);
            Assert.That(matches.Count, Is.EqualTo(1), "class " + name + " の宣言がちょうど 1 つ見つからない");
            return BlockAt(code, matches[0].Index + matches[0].Length - 1);
        }

        private static Span BlockAt(string code, int open)
        {
            var close = Matching(code, open);
            return new Span(code.Substring(open + 1, close - open - 1), open + 1);
        }

        /// <summary>
        /// scope の直下から、戻り値が void で名前が name のメソッドをちょうど 1 つ探す。式本体（=&gt;）も受け付ける。
        /// パラメーターの名前は、各パラメーターの最後の識別子（型がジェネリックでもよい）。
        /// </summary>
        private static Method FindVoidMethod(Span scope, string name)
        {
            var declaration = new Regex(@"(?<![\w.])void\s+@?" + Regex.Escape(name) + @"\s*\(([^()]*)\)\s*(\{|=>)");
            var matches = declaration.Matches(scope.Text).Cast<Match>().Where(m => Depth(scope, scope.Start + m.Index) == 0).ToList();
            Assert.That(matches.Count, Is.EqualTo(1), "void " + name + " の宣言がちょうど 1 つ見つからない");

            var match = matches[0];
            var parameterNames = new List<string>();
            var parameterList = match.Groups[1].Value.Trim();
            if (parameterList.Length > 0)
            {
                foreach (var parameter in SplitParameters(parameterList))
                {
                    var last = Regex.Match(parameter, @"@?([A-Za-z_]\w*)\s*$");
                    Assert.That(last.Success, Is.True, name + " のパラメーターが「型 名前」の形ではない: " + parameter.Trim());
                    parameterNames.Add(last.Groups[1].Value);
                }
            }

            var marker = match.Groups[2];
            if (marker.Value == "{")
            {
                var body = BlockAt(scope.Text, marker.Index);
                return new Method(parameterNames, new Span(body.Text, scope.Start + body.Start));
            }

            var expressionStart = marker.Index + marker.Length;
            var end = scope.Text.IndexOf(';', expressionStart);
            Assert.That(end, Is.GreaterThan(0), name + " の式本体の終わりが見つからない");
            return new Method(parameterNames, new Span(scope.Text.Substring(expressionStart, end + 1 - expressionStart), scope.Start + expressionStart));
        }

        /// <summary>パラメーターの並びを、&lt; &gt; の外にある , で分ける。</summary>
        private static List<string> SplitParameters(string list)
        {
            var parts = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < list.Length; i++)
            {
                var c = list[i];
                if (c == '<')
                {
                    depth++;
                }
                else if (c == '>')
                {
                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    parts.Add(list.Substring(start, i - start));
                    start = i + 1;
                }
            }

            parts.Add(list.Substring(start));
            return parts;
        }
    }
}
