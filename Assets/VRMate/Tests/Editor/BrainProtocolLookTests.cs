using System;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 見る先（単独の look メッセージと、say の look）の読み方。
    /// 名前は "cursor"・"window"・"user" の 3 つだけで、比べ方は序数（大文字小文字・空白・全角をそろえない）。
    /// </summary>
    public class BrainProtocolLookTests
    {
        private const string Audio = "UklGRg==";
        private const string Visemes = "[{\"t\":0,\"v\":\"aa\"},{\"t\":0.5,\"v\":\"sil\"}]";

        // 理由の文字列は「同じ理由ごとに 1 回だけ警告」の鍵になるので、巨大な値でも長さが有界であること
        private const int MaxReasonLength = 160;

        private static readonly object[] Targets =
        {
            new object[] { "cursor", LookTargetKind.Cursor },
            new object[] { "window", LookTargetKind.Window },
            new object[] { "user", LookTargetKind.User },
        };

        // どれも JSON として正しく、target として使えない値
        private static readonly string[] BadTargetLiterals =
        {
            "\"\"",
            "\"Cursor\"",
            "\"WINDOW\"",
            "\"User\"",
            "\" user\"",
            "\"user \"",
            "\"\\twindow\"",
            "\"cursor\\n\"",
            "\"cursor\\u0000\"",
            "\"\\u00a0user\"",
            "\"user\\u3000\"",
            "\"ｕｓｅｒ\"",
            "\"ｗｉｎｄｏｗ\"",
            "\"windows\"",
            "\"none\"",
            "\"point\"",
            "\"screen\"",
            "1",
            "0",
            "true",
            "false",
            "[]",
            "[\"cursor\"]",
            "{}",
            "{\"target\":\"window\"}",
        };

        private static string SayJson(string lookFields)
        {
            return "{\"type\":\"say\",\"id\":7,\"turn\":3,\"text\":\"こんにちは\",\"audio\":\"" + Audio + "\",\"visemes\":" + Visemes
                + (string.IsNullOrEmpty(lookFields) ? string.Empty : "," + lookFields) + "}";
        }

        private static string LookJson(string targetLiteral)
        {
            return "{\"type\":\"look\",\"target\":" + targetLiteral + "}";
        }

        private static SayMessage ParseSay(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<SayMessage>(), "say として読めない: " + Visible(json) + " → " + Describe(message));
            var say = (SayMessage)message;
            Assert.That(say.Problems, Is.Not.Null, "Problems が null");
            return say;
        }

        private static InvalidMessage ParseCueInvalid(string json)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<InvalidMessage>(), "不正として扱われない: " + Visible(json) + " → " + Describe(message));
            var invalid = (InvalidMessage)message;
            Assert.That(invalid.Reason, Is.Not.Null.And.Not.Empty, "Reason が空: " + Visible(json));
            Assert.That(invalid.Id.HasValue, Is.False, "look のメッセージに id は無い: " + Visible(json));
            Assert.That(invalid.IsCue, Is.True, "合図の誤り（名前ごとに 1 回だけ警告）として扱われない: " + Visible(json) + " → " + invalid.Reason);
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

            return message == null ? "null" : message.GetType().Name;
        }

        private static string Visible(string value)
        {
            var builder = new StringBuilder();
            foreach (var c in value)
            {
                if (c < 0x20 || c == 0x7F)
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

        /// <summary>say のほかのフィールドが、見る先の扱いに関係なくそのまま読めていること。</summary>
        private static void AssertSayFieldsIntact(SayMessage say, string because)
        {
            Assert.That(say.Id, Is.EqualTo(7L), because);
            Assert.That(say.Turn, Is.EqualTo(3L), because);
            Assert.That(say.Text, Is.EqualTo("こんにちは"), because);
            Assert.That(say.HasAudio, Is.True, because);
            Assert.That(say.AudioBase64, Is.EqualTo(Audio), because);
            Assert.That(say.Visemes, Is.Not.Null, because);
            Assert.That(say.Visemes.Count, Is.EqualTo(2), because);
        }

        private static string LookReason(string targetLiteral)
        {
            return ParseCueInvalid(LookJson(targetLiteral)).Reason;
        }

        private static string SayLookProblem(string targetLiteral)
        {
            var say = ParseSay(SayJson("\"look\":" + targetLiteral));
            Assert.That(say.Problems.Count, Is.EqualTo(1), Visible(targetLiteral));
            return say.Problems[0];
        }

        // ---- 単独の look ----

        [TestCaseSource(nameof(Targets))]
        public void Parse_ReturnsLookMessage_WhenTargetIsOneOfTheThreeNames(string name, LookTargetKind expected)
        {
            var message = BrainProtocol.Parse(LookJson(TestJson.Quote(name)));

            Assert.That(message, Is.InstanceOf<LookMessage>(), name + " → " + Describe(message));
            Assert.That(((LookMessage)message).Target, Is.EqualTo(expected));
        }

        [Test]
        public void Parse_ReturnsLookMessage_WhenLookMessageHasExtraFields()
        {
            var message = BrainProtocol.Parse("{\"id\":\"x\",\"target\":\"window\",\"name\":\"../x\",\"type\":\"look\",\"nested\":{\"type\":\"cancel\"}}");

            Assert.That(message, Is.InstanceOf<LookMessage>(), Describe(message));
            Assert.That(((LookMessage)message).Target, Is.EqualTo(LookTargetKind.Window));
        }

        [Test]
        public void Parse_ReturnsCueInvalid_WhenLookTargetIsMissingOrNull()
        {
            ParseCueInvalid("{\"type\":\"look\"}");
            ParseCueInvalid("{\"type\":\"look\",\"target\":null}");
            ParseCueInvalid("{\"type\":\"look\",\"Target\":\"window\"}");
            ParseCueInvalid("{\"type\":\"look\",\"name\":\"window\"}");
        }

        [Test]
        public void Parse_ReturnsCueInvalid_WhenLookTargetIsNotOneOfTheThreeNames()
        {
            foreach (var literal in BadTargetLiterals)
            {
                ParseCueInvalid(LookJson(literal));
            }
        }

        [Test]
        public void Parse_ReturnsInvalid_WhenLookMessageHasDuplicateTarget()
        {
            var message = BrainProtocol.Parse("{\"type\":\"look\",\"target\":\"window\",\"target\":\"user\"}");

            Assert.That(message, Is.InstanceOf<InvalidMessage>(), Describe(message));
        }

        [Test]
        public void Parse_KeepsTypeMatchingExact_WhenLookTypeDiffersOnlyInCaseOrSpacing()
        {
            foreach (var type in new[] { "Look", "LOOK", " look", "look ", "looks" })
            {
                var message = BrainProtocol.Parse("{\"type\":" + TestJson.Quote(type) + ",\"target\":\"window\"}");

                Assert.That(message, Is.InstanceOf<IgnoredMessage>(), "type=" + type + " → " + Describe(message));
            }
        }

        // ---- 理由の文字列（警告の鍵） ----

        [Test]
        public void Reason_IsBoundedAndHoldsAtMost40CharactersOfRawValue_WhenLookTargetIsHuge()
        {
            var huge = TestJson.Quote(new string('Q', 100000));

            foreach (var reason in new[] { LookReason(huge), SayLookProblem(huge) })
            {
                Assert.That(reason.Length, Is.LessThanOrEqualTo(MaxReasonLength), reason.Substring(0, Math.Min(200, reason.Length)));
                Assert.That(reason.Contains(new string('Q', 41)), Is.False, "生の値を 40 文字より多く含む");
            }
        }

        [Test]
        public void Reason_IsBounded_WhenLookTargetIsHugeNonStringValue()
        {
            var hugeArray = "[" + string.Join(",", Enumerable.Repeat("\"QQQQQQQQQQ\"", 10000)) + "]";
            var hugeObject = "{" + string.Join(",", Enumerable.Range(0, 10000).Select(i => "\"k" + i + "\":\"QQQQQQQQQQ\"")) + "}";

            foreach (var literal in new[] { hugeArray, hugeObject })
            {
                foreach (var reason in new[] { LookReason(literal), SayLookProblem(literal) })
                {
                    Assert.That(reason.Length, Is.LessThanOrEqualTo(MaxReasonLength), reason.Substring(0, Math.Min(200, reason.Length)));
                    Assert.That(reason.Contains("QQQQQQQQQQ"), Is.False, "文字列でない値の中身が理由に入っている");
                }
            }
        }

        [Test]
        public void Reason_IsSameString_WhenSameLookInputIsParsedAgain()
        {
            foreach (var literal in BadTargetLiterals.Concat(new[] { TestJson.Quote(new string('Q', 5000)) }))
            {
                Assert.That(LookReason(literal), Is.EqualTo(LookReason(literal)), "look " + Visible(literal));
                Assert.That(SayLookProblem(literal), Is.EqualTo(SayLookProblem(literal)), "say.look " + Visible(literal));
            }
        }

        [Test]
        public void Reason_Differs_WhenUnusableLookTargetsDifferWithinFirst40Characters()
        {
            var stem = new string('Q', 39);
            var pairs = new[]
            {
                new[] { "Window", "WINDOW" },
                new[] { "user ", " user" },
                new[] { "a", "b" },
                new[] { stem + "1" + new string('Z', 20), stem + "2" + new string('Z', 20) },
            };

            foreach (var pair in pairs)
            {
                var left = TestJson.Quote(pair[0]);
                var right = TestJson.Quote(pair[1]);

                Assert.That(LookReason(left), Is.Not.EqualTo(LookReason(right)), "look: " + pair[0] + " / " + pair[1]);
                Assert.That(SayLookProblem(left), Is.Not.EqualTo(SayLookProblem(right)), "say.look: " + pair[0] + " / " + pair[1]);
            }
        }

        [Test]
        public void Parse_ReturnsInvalidWithoutThrowing_ForEveryProperPrefixOfLookMessage()
        {
            const string message = "{\"type\":\"look\",\"target\":\"window\"}";
            for (var length = 0; length < message.Length; length++)
            {
                var prefix = message.Substring(0, length);
                BrainMessage result = null;
                Assert.DoesNotThrow(() => result = BrainProtocol.Parse(prefix), "prefix: " + prefix);
                Assert.That(result, Is.InstanceOf<InvalidMessage>(), "prefix: " + prefix + " → " + Describe(result));
            }
        }

        // ---- say の look ----

        [Test]
        public void SayMessage_HasNoLook_WhenConstructedWithoutLook()
        {
            var say = new SayMessage(1, 2, "text", false, null, null, "happy", "wave");

            Assert.That(say.Look, Is.Null);
        }

        [Test]
        public void SayMessage_KeepsLook_WhenGivenByName()
        {
            var say = new SayMessage(1, 2, "text", false, null, null, look: LookTargetKind.User);

            Assert.That(say.Look, Is.EqualTo(LookTargetKind.User));
        }

        [Test]
        public void Parse_ReturnsSayWithoutLookOrProblems_WhenSayLookIsMissingOrJsonNull()
        {
            foreach (var fields in new[] { null, "\"look\":null" })
            {
                var because = fields ?? "フィールドなし";
                var say = ParseSay(SayJson(fields));

                AssertSayFieldsIntact(say, because);
                Assert.That(say.Look, Is.Null, because);
                Assert.That(say.Problems, Is.Empty, because);
            }
        }

        [TestCaseSource(nameof(Targets))]
        public void Parse_KeepsLook_WhenSayLookIsOneOfTheThreeNames(string name, LookTargetKind expected)
        {
            var say = ParseSay(SayJson("\"look\":" + TestJson.Quote(name)));

            AssertSayFieldsIntact(say, name);
            Assert.That(say.Look, Is.EqualTo(expected));
            Assert.That(say.Problems, Is.Empty);
        }

        [Test]
        public void Parse_KeepsLook_WhenSayHasNoAudio()
        {
            var say = ParseSay("{\"type\":\"say\",\"id\":1,\"turn\":1,\"text\":\"a\",\"look\":\"window\"}");

            Assert.That(say.HasAudio, Is.False);
            Assert.That(say.Look, Is.EqualTo(LookTargetKind.Window));
            Assert.That(say.Problems, Is.Empty);
        }

        [Test]
        public void Parse_DropsLookWithOneProblemButKeepsSayAndOtherCues_WhenSayLookIsUnusable()
        {
            foreach (var literal in BadTargetLiterals)
            {
                var because = "look=" + Visible(literal);
                var say = ParseSay(SayJson("\"expression\":\"happy\",\"motion\":\"wave\",\"look\":" + literal));

                AssertSayFieldsIntact(say, because);
                Assert.That(say.Look, Is.Null, because);
                Assert.That(say.Expression, Is.EqualTo("happy"), because);
                Assert.That(say.Motion, Is.EqualTo("wave"), because);
                Assert.That(say.Problems.Count, Is.EqualTo(1), because);
                Assert.That(say.Problems[0], Is.Not.Null.And.Not.Empty, because);
            }
        }

        [Test]
        public void Parse_ReportsEveryProblem_WhenSayLookAndExpressionAreBothUnusable()
        {
            var say = ParseSay(SayJson("\"expression\":\"Joy\",\"motion\":\"bow\",\"look\":\"Window\""));

            AssertSayFieldsIntact(say, "表情と見る先が不正");
            Assert.That(say.Expression, Is.Null);
            Assert.That(say.Motion, Is.EqualTo("bow"));
            Assert.That(say.Look, Is.Null);
            Assert.That(say.Problems.Count, Is.EqualTo(2));
            Assert.That(say.Problems[0], Is.Not.EqualTo(say.Problems[1]), "表情と見る先の理由は種類で区別できる");
        }

        [Test]
        public void Parse_KeepsValidLook_WhenOnlyExpressionAndMotionAreUnusable()
        {
            var say = ParseSay(SayJson("\"expression\":\"Joy\",\"motion\":\"../x\",\"look\":\"user\""));

            AssertSayFieldsIntact(say, "表情とモーションが不正");
            Assert.That(say.Look, Is.EqualTo(LookTargetKind.User));
            Assert.That(say.Problems.Count, Is.EqualTo(2));
        }

        [Test]
        public void Parse_KeepsSayWithOneProblem_WhenSayLookIs100000Characters()
        {
            var say = ParseSay(SayJson("\"look\":" + TestJson.Quote(new string('Q', 100000))));

            AssertSayFieldsIntact(say, "長い文字列");
            Assert.That(say.Look, Is.Null);
            Assert.That(say.Problems.Count, Is.EqualTo(1));
        }
    }
}
