using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ツールの印の知らせ（tools）の読み方。
    /// turn が 64 ビット整数で、calls が 1 件以上の配列で、各要素が object で、その name が文字列か null、ok が真偽値のときだけ ToolsMessage になり、
    /// calls の順番と name・ok の値をそのまま持つ（name の文字列は何であっても書き換えない）。
    /// どれか 1 つでもこの形から外れれば InvalidMessage（Id は null、表情・モーションのメッセージではない）。知らないフィールドは無視する。
    /// type が tools とちょうど一致しないものは、今までどおり知らない type として IgnoredMessage。
    /// 頭脳は ensure_ascii の JSON（非 ASCII を \uXXXX で書く）で送るので、その形でも確かめる。
    /// </summary>
    public class BrainProtocolToolsTests
    {
        private const string ValidCalls = "[{\"name\":\"current_time\",\"ok\":true}]";

        private static string ToolsJson(string turnLiteral, string callsLiteral, string extra = "")
        {
            var parts = new List<string> { "\"type\":\"tools\"" };
            if (turnLiteral != null)
            {
                parts.Add("\"turn\":" + turnLiteral);
            }

            if (callsLiteral != null)
            {
                parts.Add("\"calls\":" + callsLiteral);
            }

            if (!string.IsNullOrEmpty(extra))
            {
                parts.Add(extra);
            }

            return "{" + string.Join(",", parts) + "}";
        }

        private static ToolsMessage ParseTools(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<ToolsMessage>(), "tools として読めない: " + Visible(json) + " → " + Describe(message));
            var tools = (ToolsMessage)message;
            Assert.That(tools.Calls, Is.Not.Null, "Calls が null: " + Visible(json));
            return tools;
        }

        private static InvalidMessage ParseInvalid(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<InvalidMessage>(), "不正として扱われない: " + Visible(json) + " → " + Describe(message));
            var invalid = (InvalidMessage)message;
            Assert.That(invalid.Reason, Is.Not.Null.And.Not.Empty, "Reason が空: " + Visible(json));
            Assert.That(invalid.Id.HasValue, Is.False, "tools に say の id は無い: " + Visible(json));
            Assert.That(invalid.IsCue, Is.False, "tools は表情・モーションのメッセージではない: " + Visible(json));
            return invalid;
        }

        /// <summary>calls を「名前:成否」の並びにする（名前は見える形に）。</summary>
        private static string DescribeCalls(IReadOnlyList<ToolCall> calls)
        {
            return "[" + string.Join(" ", calls.Select(call => (call.Name == null ? "null" : "\"" + Visible(call.Name) + "\"") + ":" + call.Ok)) + "]";
        }

        /// <summary>
        /// 頭脳（Python の json.dumps(ensure_ascii=True)）と同じ形の JSON 文字列リテラルにする。
        /// 空白から ~ までの外側（制御文字・DEL・非 ASCII）は UTF-16 の単位ごとに小文字の \uXXXX で書く。
        /// </summary>
        private static string AsciiQuote(string value)
        {
            var builder = new StringBuilder("\"");
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < 0x20 || c > 0x7E)
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            var quoted = builder.Append('"').ToString();
            Assert.That(quoted.All(c => c >= 0x20 && c <= 0x7E), Is.True, "ensure_ascii の形になっていない: " + Visible(quoted));
            return quoted;
        }

        private static IgnoredMessage ParseIgnored(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<IgnoredMessage>(), "無視として扱われない: " + Visible(json) + " → " + Describe(message));
            var ignored = (IgnoredMessage)message;
            Assert.That(ignored.Reason, Is.Not.Null.And.Not.Empty, "Reason が空: " + Visible(json));
            return ignored;
        }

        private static string Describe(BrainMessage message)
        {
            var invalid = message as InvalidMessage;
            if (invalid != null)
            {
                return "InvalidMessage(" + invalid.Reason + ")";
            }

            var ignored = message as IgnoredMessage;
            if (ignored != null)
            {
                return "IgnoredMessage(" + ignored.Reason + ")";
            }

            return message == null ? "null" : message.GetType().Name;
        }

        /// <summary>制御文字・行区切り・ゼロ幅などを \uXXXX で見える形にし、長いものは切る。</summary>
        private static string Visible(string value)
        {
            if (value == null)
            {
                return "null";
            }

            var builder = new StringBuilder();
            foreach (var c in value)
            {
                if (c < 0x20 || c == 0x7F || c == 0x0085 || (c >= 0x2028 && c <= 0x202E) || c == 0x200B || c == 0xFEFF || char.IsSurrogate(c))
                {
                    builder.Append("\\u").Append(((int)c).ToString("X4"));
                }
                else
                {
                    builder.Append(c);
                }
            }

            return builder.Length > 200 ? builder.ToString(0, 200) + "...(" + value.Length + ")" : builder.ToString();
        }

        // ---- 正しい形 ----

        /// <summary>turn が整数で、calls の各要素が name（文字列か null）と ok（真偽値）を持つ tools は、ToolsMessage として読め、順番と値が保たれる。</summary>
        [Test]
        public void Parse_ReturnsToolsWithTurnAndCallsInOrder_WhenShapeIsValid()
        {
            var tools = ParseTools(ToolsJson("7", "[{\"name\":\"current_time\",\"ok\":true},{\"name\":null,\"ok\":false},{\"name\":\"web__search\",\"ok\":true},{\"name\":\"current_time\",\"ok\":false}]"));

            Assert.That(tools.Turn, Is.EqualTo(7));
            Assert.That(DescribeCalls(tools.Calls), Is.EqualTo("[\"current_time\":True null:False \"web__search\":True \"current_time\":False]"));
        }

        /// <summary>calls が 1 件だけの tools も読める。</summary>
        [Test]
        public void Parse_ReturnsTools_WhenCallsHasOneElement()
        {
            var tools = ParseTools(ToolsJson("1", "[{\"name\":null,\"ok\":true}]"));

            Assert.That(tools.Calls.Count, Is.EqualTo(1));
            Assert.That(tools.Calls[0].Name, Is.Null);
            Assert.That(tools.Calls[0].Ok, Is.True);
        }

        /// <summary>turn は 64 ビット整数の範囲ならそのまま読む（0・負・両端）。</summary>
        [TestCase("0", 0L)]
        [TestCase("-1", -1L)]
        [TestCase("9223372036854775807", long.MaxValue)]
        [TestCase("-9223372036854775808", long.MinValue)]
        public void Parse_KeepsTurn_WhenTurnIsAny64BitInteger(string literal, long expected)
        {
            Assert.That(ParseTools(ToolsJson(literal, ValidCalls)).Turn, Is.EqualTo(expected));
        }

        // name に届きうる文字列。空・空白・改行・タグ・Markdown・制御文字・行区切り・双方向制御・ゼロ幅・サロゲートペア・長い文字列
        private static readonly string[] AnyNames =
        {
            "",
            " ",
            "  current_time  ",
            "Current_Time",
            "a\nb",
            "a\r\nb",
            "<b>x</b>",
            "<color=red>x",
            "**x**",
            "✓ 時刻",
            "時刻",
            "a" + (char)0 + "b",
            "a" + (char)0x0085 + "b",
            "a" + (char)0x2028 + "b",
            "a" + (char)0x2029 + "b",
            (char)0x202E + "abc",
            "x" + (char)0x200B,
            (char)0xFEFF + "x",
            char.ConvertFromUtf32(0x1F600) + char.ConvertFromUtf32(0x20BB7),
            "\"quoted\" \\ back",
            new string('n', 10000),
        };

        /// <summary>name の文字列は、どんな中身でも（どちらの JSON の書き方でも）書き換えずにそのまま読む。</summary>
        [Test]
        public void Parse_KeepsNameUnchanged_ForAnyString()
        {
            foreach (var name in AnyNames)
            {
                foreach (var literal in new[] { TestJson.Quote(name), AsciiQuote(name) })
                {
                    var tools = ParseTools(ToolsJson("1", "[{\"name\":" + literal + ",\"ok\":false}]"));

                    Assert.That(tools.Calls.Count, Is.EqualTo(1), Visible(literal));
                    Assert.That(tools.Calls[0].Name, Is.EqualTo(name), Visible(literal));
                    Assert.That(tools.Calls[0].Ok, Is.False, Visible(literal));
                }
            }
        }

        /// <summary>calls が多くても、全件を順番どおりに読む。</summary>
        [Test]
        public void Parse_KeepsAllCallsInOrder_WhenCallsAreMany()
        {
            const int count = 5000;
            var elements = Enumerable.Range(0, count).Select(i => "{\"name\":\"tool_" + i + "\",\"ok\":" + (i % 3 == 0 ? "false" : "true") + "}");

            var tools = ParseTools(ToolsJson("2", "[" + string.Join(",", elements) + "]"));

            Assert.That(tools.Calls.Count, Is.EqualTo(count));
            for (var i = 0; i < count; i++)
            {
                Assert.That(tools.Calls[i].Name, Is.EqualTo("tool_" + i), "位置 " + i);
                Assert.That(tools.Calls[i].Ok, Is.EqualTo(i % 3 != 0), "位置 " + i);
            }
        }

        // ---- 知らないフィールド ----

        /// <summary>tools にも calls の要素にも知らないフィールドがあっても、キーの順・前後の空白と改行が違っても、読み方は変わらない。</summary>
        [Test]
        public void Parse_IgnoresUnknownFields_WhenToolsHasExtraFields()
        {
            var inputs = new[]
            {
                ToolsJson("3", ValidCalls, "\"id\":9,\"text\":\"x\",\"state\":\"on\",\"nested\":{\"type\":\"say\"},\"list\":[1,null],\"n\":NaN"),
                "{\"calls\":[{\"name\":\"current_time\",\"ok\":true}],\"turn\":3,\"type\":\"tools\"}",
                ToolsJson("3", "[{\"ok\":true,\"args\":{\"q\":\"x\"},\"name\":\"current_time\",\"error\":null,\"elapsed\":1.5}]"),
                "  {\r\n \"type\" : \"tools\" ,\n\t\"turn\" : 3 , \"calls\" : [ { \"name\" : \"current_time\" , \"ok\" : true } ] }  \r\n",
            };

            foreach (var json in inputs)
            {
                var tools = ParseTools(json);

                Assert.That(tools.Turn, Is.EqualTo(3), Visible(json));
                Assert.That(DescribeCalls(tools.Calls), Is.EqualTo("[\"current_time\":True]"), Visible(json));
            }
        }

        // ---- 形の誤り ----

        // 文字列・数・真偽・null・配列・object の各型の代表
        private static readonly string[] NonIntegerLiterals = { "null", "\"1\"", "\"\"", "1.5", "1.0", "1e3", "-0.0", "NaN", "Infinity", "true", "false", "[]", "[1]", "{}", "{\"turn\":1}" };

        /// <summary>turn が無い・整数でない（null・文字列・小数・指数表記・NaN・真偽値・配列・object）・64 ビットの範囲外なら、形の誤りとして扱う。</summary>
        [Test]
        public void Parse_ReturnsInvalid_WhenTurnIsMissingOrNotA64BitInteger()
        {
            ParseInvalid(ToolsJson(null, ValidCalls));
            ParseInvalid(ToolsJson(null, ValidCalls, "\"Turn\":1"));
            foreach (var literal in NonIntegerLiterals.Concat(new[] { "9223372036854775808", "-9223372036854775809", "18446744073709551616" }))
            {
                ParseInvalid(ToolsJson(literal, ValidCalls));
            }
        }

        /// <summary>calls が無い・配列でない（null・文字列・数・真偽値・object）・空の配列なら、形の誤りとして扱う。</summary>
        [Test]
        public void Parse_ReturnsInvalid_WhenCallsIsMissingNotArrayOrEmpty()
        {
            ParseInvalid(ToolsJson("1", null));
            ParseInvalid(ToolsJson("1", null, "\"Calls\":" + ValidCalls));
            foreach (var literal in new[] { "null", "\"[]\"", "0", "1", "true", "false", "{}", "{\"name\":\"current_time\",\"ok\":true}", "[]" })
            {
                ParseInvalid(ToolsJson("1", literal));
            }
        }

        /// <summary>calls の要素のどれか 1 つでも object でない（null・文字列・数・真偽値・配列）なら、ほかの要素が正しくても形の誤りとして扱う。</summary>
        [Test]
        public void Parse_ReturnsInvalid_WhenAnyCallIsNotObject()
        {
            const string good = "{\"name\":\"current_time\",\"ok\":true}";
            foreach (var bad in new[] { "null", "\"current_time\"", "1", "true", "false", "[]", "[" + good + "]" })
            {
                ParseInvalid(ToolsJson("1", "[" + bad + "]"));
                ParseInvalid(ToolsJson("1", "[" + good + "," + bad + "]"));
                ParseInvalid(ToolsJson("1", "[" + bad + "," + good + "]"));
            }
        }

        /// <summary>name が無い・文字列でも null でもない（数・真偽値・配列・object）要素が 1 つでもあれば、形の誤りとして扱う。</summary>
        [Test]
        public void Parse_ReturnsInvalid_WhenAnyNameIsMissingOrNotStringOrNull()
        {
            const string good = "{\"name\":\"current_time\",\"ok\":true}";
            var bads = new List<string> { "{\"ok\":true}", "{\"Name\":\"current_time\",\"ok\":true}", "{}" };
            foreach (var literal in new[] { "0", "1", "1.5", "true", "false", "[]", "[\"current_time\"]", "{}", "{\"name\":\"current_time\"}" })
            {
                bads.Add("{\"name\":" + literal + ",\"ok\":true}");
            }

            foreach (var bad in bads)
            {
                ParseInvalid(ToolsJson("1", "[" + bad + "]"));
                ParseInvalid(ToolsJson("1", "[" + good + "," + bad + "]"));
            }
        }

        /// <summary>ok が無い・真偽値でない（null・文字列・数・配列・object）要素が 1 つでもあれば、形の誤りとして扱う。</summary>
        [Test]
        public void Parse_ReturnsInvalid_WhenAnyOkIsMissingOrNotBoolean()
        {
            const string good = "{\"name\":\"current_time\",\"ok\":true}";
            var bads = new List<string> { "{\"name\":\"current_time\"}", "{\"name\":\"current_time\",\"Ok\":true}", "{\"name\":null}" };
            foreach (var literal in new[] { "null", "\"true\"", "\"false\"", "\"\"", "0", "1", "1.0", "[]", "[true]", "{}" })
            {
                bads.Add("{\"name\":\"current_time\",\"ok\":" + literal + "}");
            }

            foreach (var bad in bads)
            {
                ParseInvalid(ToolsJson("1", "[" + bad + "]"));
                ParseInvalid(ToolsJson("1", "[" + good + "," + bad + "]"));
            }
        }

        // ---- どんな入力でも例外を出さない ----

        /// <summary>tools を乱数で書き換えた入力でも、例外を出さず null も返さず、ToolsMessage になるのは形が正しいときだけで、値はそのまま読める。</summary>
        [Test]
        public void Parse_NeverThrowsAndReturnsToolsOnlyForValidShape_ForRandomMutations()
        {
            var bases = new[]
            {
                "{\"type\":\"tools\",\"turn\":12,\"calls\":[{\"name\":\"current_time\",\"ok\":true},{\"name\":null,\"ok\":false}]}",
                "{\"type\":\"tools\",\"turn\":-3,\"calls\":[{\"name\":\"\",\"ok\":false}]}",
            };
            var alphabet = "{}[]\":,0123456789.-eE+tfnulor aNIsck\\/é😀\u0000";
            var random = new Random(20261211);

            for (var round = 0; round < 3000; round++)
            {
                var chars = new StringBuilder(bases[round % bases.Length]);
                var edits = 1 + random.Next(4);
                for (var e = 0; e < edits; e++)
                {
                    var position = random.Next(chars.Length + 1);
                    switch (random.Next(3))
                    {
                        case 0:
                            chars.Insert(position, alphabet[random.Next(alphabet.Length)]);
                            break;
                        case 1:
                            if (position < chars.Length)
                            {
                                chars.Remove(position, 1);
                            }

                            break;
                        default:
                            if (position < chars.Length)
                            {
                                chars[position] = alphabet[random.Next(alphabet.Length)];
                            }

                            break;
                    }
                }

                var json = chars.ToString();
                BrainMessage result = null;
                Assert.DoesNotThrow(() => result = BrainProtocol.Parse(json), "json: " + Visible(json));
                Assert.That(result, Is.Not.Null, "json: " + Visible(json));

                var tools = result as ToolsMessage;
                if (tools != null)
                {
                    var parsed = TestJson.ReadObject(json);
                    Assert.That((string)parsed["type"], Is.EqualTo("tools"), Visible(json));
                    Assert.That(tools.Turn, Is.EqualTo((long)parsed["turn"]), Visible(json));
                    var calls = (Newtonsoft.Json.Linq.JArray)parsed["calls"];
                    Assert.That(tools.Calls.Count, Is.EqualTo(calls.Count), Visible(json));
                    for (var i = 0; i < calls.Count; i++)
                    {
                        Assert.That(tools.Calls[i].Name, Is.EqualTo((string)calls[i]["name"]), Visible(json));
                        Assert.That(tools.Calls[i].Ok, Is.EqualTo((bool)calls[i]["ok"]), Visible(json));
                    }
                }
            }
        }

        // ---- type はちょうど一致するときだけ ----

        /// <summary>type が tools と大文字・空白・綴り・字形だけ違うものは、形の正しい tools の中身があっても、知らない type として無視する。</summary>
        [Test]
        public void Parse_ReturnsIgnored_WhenTypeDiffersFromToolsOnlyInCaseSpacingOrSpelling()
        {
            var types = new[]
            {
                "Tools",
                "TOOLS",
                " tools",
                "tools ",
                "tools\n",
                "tool",
                "toolz",
                "tool_calls",
                "tools_calls",
                "ｔｏｏｌｓ",
                "tools" + (char)0x200B,
                (char)0xFEFF + "tools",
            };

            foreach (var type in types)
            {
                ParseIgnored("{\"type\":" + TestJson.Quote(type) + ",\"turn\":1,\"calls\":" + ValidCalls + "}");
            }
        }

        /// <summary>知らない type は、tools と同じ形の中身を持っていても、今までどおり無視する。</summary>
        [TestCase("{\"type\":\"future_type\",\"turn\":1,\"calls\":[{\"name\":\"current_time\",\"ok\":true}]}")]
        [TestCase("{\"type\":\"unknown\"}")]
        [TestCase("{\"type\":\"\",\"turn\":1,\"calls\":[]}")]
        public void Parse_ReturnsIgnored_ForUnknownTypeAsBefore(string json)
        {
            ParseIgnored(json);
        }
    }
}
