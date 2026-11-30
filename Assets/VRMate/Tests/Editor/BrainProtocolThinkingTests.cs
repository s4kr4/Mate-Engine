using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 考え中の知らせ（thinking）の読み方。listen と同じ区別をする。
    /// state が on・off とちょうど一致する文字列のときだけ ThinkingMessage になり、IsOn は on なら true、off なら false。
    /// それ以外の文字列（大文字違い・前後の空白・全角など）は知らない値として IgnoredMessage、state が無い・文字列でないときは InvalidMessage。
    /// 知らないフィールドは無視する。頭脳は ensure_ascii の JSON（非 ASCII を \uXXXX で書く）で送るので、その形でも確かめる。
    /// </summary>
    public class BrainProtocolThinkingTests
    {
        // 理由の文字列はログに毎回出るので、巨大な値でも長さが有界であること
        private const int MaxReasonLength = 160;

        private static string ThinkingJson(string stateLiteral, string extra = "")
        {
            var parts = new List<string> { "\"type\":\"thinking\"" };
            if (stateLiteral != null)
            {
                parts.Add("\"state\":" + stateLiteral);
            }

            if (!string.IsNullOrEmpty(extra))
            {
                parts.Add(extra);
            }

            return "{" + string.Join(",", parts) + "}";
        }

        private static ThinkingMessage ParseThinking(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<ThinkingMessage>(), "thinking として読めない: " + Visible(json) + " → " + Describe(message));
            return (ThinkingMessage)message;
        }

        private static IgnoredMessage ParseIgnored(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<IgnoredMessage>(), "無視として扱われない: " + Visible(json) + " → " + Describe(message));
            var ignored = (IgnoredMessage)message;
            Assert.That(ignored.Reason, Is.Not.Null.And.Not.Empty, "Reason が空: " + Visible(json));
            return ignored;
        }

        private static InvalidMessage ParseInvalid(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<InvalidMessage>(), "不正として扱われない: " + Visible(json) + " → " + Describe(message));
            var invalid = (InvalidMessage)message;
            Assert.That(invalid.Reason, Is.Not.Null.And.Not.Empty, "Reason が空: " + Visible(json));
            Assert.That(invalid.Id.HasValue, Is.False, "thinking に say の id は無い: " + Visible(json));
            Assert.That(invalid.IsCue, Is.False, "thinking は表情・モーションのメッセージではない: " + Visible(json));
            return invalid;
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

            var thinking = message as ThinkingMessage;
            if (thinking != null)
            {
                return "ThinkingMessage(" + (thinking.IsOn ? "on" : "off") + ")";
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

        // ---- on と off ----

        /// <summary>state が on なら考え中の始まり（IsOn が true）、off なら終わり（IsOn が false）として読む。</summary>
        [Test]
        public void Parse_ReturnsThinkingWithIsOn_WhenStateIsOnOrOff()
        {
            Assert.That(ParseThinking(ThinkingJson("\"on\"")).IsOn, Is.True, "on");
            Assert.That(ParseThinking(ThinkingJson("\"off\"")).IsOn, Is.False, "off");
        }

        /// <summary>同じ文字列の別の書き方（\u006f は o、\u006e は n、\u0066 は f）でも on・off として読む。</summary>
        [Test]
        public void Parse_ReturnsThinkingWithIsOn_WhenStateIsWrittenWithUnicodeEscapes()
        {
            var cases = new[]
            {
                ("\"\\u006fn\"", true),
                ("\"\\u006f\\u006e\"", true),
                ("\"o\\u0066f\"", false),
                ("\"\\u006F\\u0066\\u0066\"", false),
            };

            foreach (var (literal, expected) in cases)
            {
                var thinking = ParseThinking(ThinkingJson(literal));

                Assert.That(thinking.IsOn, Is.EqualTo(expected), literal);
            }
        }

        /// <summary>知らないフィールド・キーの順・前後の空白と改行は、読み方を変えない。</summary>
        [Test]
        public void Parse_IgnoresUnknownFields_WhenThinkingHasExtraFields()
        {
            var inputs = new[]
            {
                ("{\"state\":\"on\",\"type\":\"thinking\"}", true),
                (ThinkingJson("\"off\"", "\"text\":\"考え中\",\"id\":3,\"turn\":4,\"nested\":{\"type\":\"thinking\",\"state\":\"on\"}"), false),
                (ThinkingJson("\"on\"", "\"list\":[1,{\"state\":\"off\"}],\"n\":NaN,\"flag\":false,\"nil\":null"), true),
                ("  {\r\n \"type\" : \"thinking\" ,\n\t\"state\" : \"off\" }  \r\n", false),
            };

            foreach (var (json, expected) in inputs)
            {
                var thinking = ParseThinking(json);

                Assert.That(thinking.IsOn, Is.EqualTo(expected), Visible(json));
            }
        }

        /// <summary>ThinkingMessage は作ったときの IsOn をそのまま持つ。</summary>
        [Test]
        public void ThinkingMessage_KeepsIsOn_WhenConstructed()
        {
            Assert.That(new ThinkingMessage(true).IsOn, Is.True);
            Assert.That(new ThinkingMessage(false).IsOn, Is.False);
        }

        // ---- 知らない state は無視する ----

        // on・off と見た目や意味が近いが、ちょうど一致しない文字列
        private static readonly string[] UnknownStates =
        {
            "On",
            "ON",
            "Off",
            "OFF",
            "",
            " ",
            " on",
            "on ",
            "off\n",
            "\toff",
            "of",
            "offf",
            "o",
            "onn",
            "true",
            "false",
            "1",
            "0",
            "yes",
            "start",
            "thinking",
            "idle",
            "ｏｎ",
            "ｏｆｆ",
            "on" + (char)0x200B,
            (char)0xFEFF + "off",
            "on" + (char)0,
            "o" + (char)0x00AD + "n",
            "on,off",
            "null",
        };

        /// <summary>on・off 以外の文字列の state は、知らない値として無視する（どちらの書き方でも）。</summary>
        [Test]
        public void Parse_ReturnsIgnored_WhenThinkingStateIsUnknownString()
        {
            foreach (var state in UnknownStates)
            {
                ParseIgnored(ThinkingJson(TestJson.Quote(state)));
                ParseIgnored(ThinkingJson(AsciiQuote(state)));
            }
        }

        // ---- state の形の誤り ----

        /// <summary>state が文字列でない（数値・真偽値・null・配列・オブジェクト）なら、形の誤りとして扱う。</summary>
        [TestCase("null")]
        [TestCase("0")]
        [TestCase("1")]
        [TestCase("1.5")]
        [TestCase("-1")]
        [TestCase("true")]
        [TestCase("false")]
        [TestCase("NaN")]
        [TestCase("[]")]
        [TestCase("[\"on\"]")]
        [TestCase("{}")]
        [TestCase("{\"state\":\"on\"}")]
        public void Parse_ReturnsInvalid_WhenThinkingStateIsNotString(string literal)
        {
            ParseInvalid(ThinkingJson(literal));
        }

        /// <summary>state が無い（大文字違いの State や別の名前しか無い場合を含む）なら、形の誤りとして扱う。</summary>
        [Test]
        public void Parse_ReturnsInvalid_WhenThinkingStateIsMissing()
        {
            ParseInvalid(ThinkingJson(null));
            ParseInvalid(ThinkingJson(null, "\"State\":\"on\""));
            ParseInvalid(ThinkingJson(null, "\"text\":\"on\""));
        }

        /// <summary>同じキーが 2 回ある thinking は、形の誤りとして扱う。</summary>
        [TestCase("\"state\":\"off\"")]
        [TestCase("\"state\":\"on\"")]
        [TestCase("\"type\":\"thinking\"")]
        public void Parse_ReturnsInvalid_WhenThinkingHasDuplicateTopLevelKey(string duplicate)
        {
            ParseInvalid(ThinkingJson("\"on\"", duplicate));
        }

        // ---- type はちょうど一致するときだけ ----

        /// <summary>type が thinking と大文字・空白・綴りだけ違うものは、知らない type として無視する。</summary>
        [TestCase("{\"type\":\"Thinking\",\"state\":\"on\"}")]
        [TestCase("{\"type\":\"THINKING\",\"state\":\"on\"}")]
        [TestCase("{\"type\":\" thinking\",\"state\":\"on\"}")]
        [TestCase("{\"type\":\"thinking \",\"state\":\"off\"}")]
        [TestCase("{\"type\":\"think\",\"state\":\"on\"}")]
        [TestCase("{\"type\":\"thinkin\",\"state\":\"on\"}")]
        public void Parse_ReturnsIgnored_WhenTypeDiffersFromThinkingOnlyInCaseSpacingOrSpelling(string json)
        {
            ParseIgnored(json);
        }

        // ---- 理由の文字列 ----

        /// <summary>state が巨大な文字列・巨大な配列でも、理由の文字列の長さは有界。</summary>
        [Test]
        public void Reason_IsBounded_WhenThinkingStateIsHuge()
        {
            var hugeString = ThinkingJson(TestJson.Quote(new string('o', 100000)));
            var hugeArray = ThinkingJson("[" + string.Join(",", Enumerable.Repeat("\"on\"", 20000)) + "]");

            var ignored = ParseIgnored(hugeString);
            var invalid = ParseInvalid(hugeArray);

            Assert.That(ignored.Reason.Length, Is.LessThanOrEqualTo(MaxReasonLength), Visible(ignored.Reason));
            Assert.That(invalid.Reason.Length, Is.LessThanOrEqualTo(MaxReasonLength), Visible(invalid.Reason));
        }

        // ---- どんな入力でも例外を出さない ----

        /// <summary>thinking の途中で切れた JSON は、どこで切れても例外を出さず形の誤りになる。</summary>
        [Test]
        public void Parse_ReturnsInvalidWithoutThrowing_ForEveryProperPrefixOfThinking()
        {
            var messages = new[]
            {
                "{\"type\":\"thinking\",\"state\":\"on\"}",
                "{\"type\":\"thinking\",\"state\":\"off\"}",
            };

            foreach (var message in messages)
            {
                for (var length = 0; length < message.Length; length++)
                {
                    var prefix = message.Substring(0, length);
                    BrainMessage result = null;
                    Assert.DoesNotThrow(() => result = BrainProtocol.Parse(prefix), "prefix: " + prefix);
                    Assert.That(result, Is.InstanceOf<InvalidMessage>(), "prefix: " + prefix + " → " + Describe(result));
                }
            }
        }

        /// <summary>thinking を乱数で書き換えた入力でも、例外を出さず null も返さず、ThinkingMessage になるのは state がちょうど on か off のときだけ。</summary>
        [Test]
        public void Parse_NeverThrowsAndReturnsThinkingOnlyForExactStates_ForRandomMutations()
        {
            var bases = new[]
            {
                "{\"type\":\"thinking\",\"state\":\"on\"}",
                "{\"type\":\"thinking\",\"state\":\"off\"}",
            };
            var alphabet = "{}[]\":,0123456789.-eE+tfnulo aNIyOFgkhi\\/é😀\u0000";
            var random = new Random(20261130);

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

                var thinking = result as ThinkingMessage;
                if (thinking != null)
                {
                    var parsed = TestJson.ReadObject(json);
                    var state = (string)parsed["state"];
                    Assert.That(state, Is.EqualTo(thinking.IsOn ? "on" : "off"), Visible(json) + " → " + Describe(result));
                }
            }
        }
    }
}
