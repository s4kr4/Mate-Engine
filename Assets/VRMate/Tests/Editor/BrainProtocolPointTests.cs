using System;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 指す先（単独の point メッセージと、say の point）の読み方。
    /// 単独の point の名前は "cursor"・"window"・"none" の 3 つだけで、say の point は "cursor"・"window" の 2 つだけ。
    /// 比べ方は序数（大文字小文字・空白・全角をそろえない）。
    /// motion と point はどちらも腕を使うので、say に両方があれば motion を使い、point は問題の一覧に足して捨てる。
    /// </summary>
    public class BrainProtocolPointTests
    {
        private const string Audio = "UklGRg==";
        private const string Visemes = "[{\"t\":0,\"v\":\"aa\"},{\"t\":0.5,\"v\":\"sil\"}]";

        // 理由の文字列は「同じ理由ごとに 1 回だけ警告」の鍵になるので、巨大な値でも長さが有界であること
        private const int MaxReasonLength = 160;

        private static readonly object[] Targets =
        {
            new object[] { "cursor", PointTargetKind.Cursor },
            new object[] { "window", PointTargetKind.Window },
            new object[] { "none", PointTargetKind.None },
        };

        private static readonly object[] SayTargets =
        {
            new object[] { "cursor", PointTargetKind.Cursor },
            new object[] { "window", PointTargetKind.Window },
        };

        // どれも JSON として正しく、単独の point の target として使えない値
        private static readonly string[] BadTargetLiterals =
        {
            "\"\"",
            "\"Cursor\"",
            "\"WINDOW\"",
            "\"None\"",
            "\"NONE\"",
            "\" none\"",
            "\"none \"",
            "\" cursor\"",
            "\"window \"",
            "\"\\twindow\"",
            "\"cursor\\n\"",
            "\"none\\u0000\"",
            "\"\\u00a0cursor\"",
            "\"window\\u3000\"",
            "\"ｃｕｒｓｏｒ\"",
            "\"ｗｉｎｄｏｗ\"",
            "\"ｎｏｎｅ\"",
            "\"user\"",
            "\"windows\"",
            "\"point\"",
            "\"left\"",
            "1",
            "0",
            "true",
            "false",
            "[]",
            "[\"cursor\"]",
            "{}",
            "{\"target\":\"window\"}",
        };

        // say の point として使えない値: 単独の point で使えない値に、腕を下ろす "none" を足したもの
        private static readonly string[] BadSayPointLiterals = BadTargetLiterals.Concat(new[] { "\"none\"" }).ToArray();

        private static string SayJson(string fields)
        {
            return "{\"type\":\"say\",\"id\":7,\"turn\":3,\"text\":\"こんにちは\",\"audio\":\"" + Audio + "\",\"visemes\":" + Visemes
                + (string.IsNullOrEmpty(fields) ? string.Empty : "," + fields) + "}";
        }

        private static string PointJson(string targetLiteral)
        {
            return "{\"type\":\"point\",\"target\":" + targetLiteral + "}";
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
            Assert.That(invalid.Id.HasValue, Is.False, "point のメッセージに id は無い: " + Visible(json));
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

        /// <summary>say のほかのフィールドが、指す先の扱いに関係なくそのまま読めていること。</summary>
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

        private static string PointReason(string targetLiteral)
        {
            return ParseCueInvalid(PointJson(targetLiteral)).Reason;
        }

        private static string SayPointProblem(string targetLiteral)
        {
            var say = ParseSay(SayJson("\"point\":" + targetLiteral));
            Assert.That(say.Point, Is.Null, Visible(targetLiteral));
            Assert.That(say.Problems.Count, Is.EqualTo(1), Visible(targetLiteral));
            return say.Problems[0];
        }

        // ---- 単独の point ----

        [TestCaseSource(nameof(Targets))]
        public void Parse_ReturnsPointMessage_WhenTargetIsOneOfTheThreeNames(string name, PointTargetKind expected)
        {
            var message = BrainProtocol.Parse(PointJson(TestJson.Quote(name)));

            Assert.That(message, Is.InstanceOf<PointMessage>(), name + " → " + Describe(message));
            Assert.That(((PointMessage)message).Target, Is.EqualTo(expected));
        }

        [Test]
        public void Parse_ReturnsPointMessage_WhenPointMessageHasExtraFields()
        {
            var message = BrainProtocol.Parse("{\"id\":\"x\",\"target\":\"window\",\"name\":\"../x\",\"type\":\"point\",\"nested\":{\"type\":\"cancel\"}}");

            Assert.That(message, Is.InstanceOf<PointMessage>(), Describe(message));
            Assert.That(((PointMessage)message).Target, Is.EqualTo(PointTargetKind.Window));
        }

        [Test]
        public void Parse_ReturnsCueInvalid_WhenPointTargetIsMissingOrNull()
        {
            ParseCueInvalid("{\"type\":\"point\"}");
            ParseCueInvalid("{\"type\":\"point\",\"target\":null}");
            ParseCueInvalid("{\"type\":\"point\",\"Target\":\"window\"}");
            ParseCueInvalid("{\"type\":\"point\",\"name\":\"window\"}");
        }

        [Test]
        public void Parse_ReturnsCueInvalid_WhenPointTargetIsNotOneOfTheThreeNames()
        {
            foreach (var literal in BadTargetLiterals)
            {
                ParseCueInvalid(PointJson(literal));
            }
        }

        [Test]
        public void Parse_ReturnsInvalid_WhenPointMessageHasDuplicateTarget()
        {
            var message = BrainProtocol.Parse("{\"type\":\"point\",\"target\":\"window\",\"target\":\"none\"}");

            Assert.That(message, Is.InstanceOf<InvalidMessage>(), Describe(message));
        }

        [Test]
        public void Parse_KeepsTypeMatchingExact_WhenPointTypeDiffersOnlyInCaseOrSpacing()
        {
            foreach (var type in new[] { "Point", "POINT", " point", "point ", "points" })
            {
                var message = BrainProtocol.Parse("{\"type\":" + TestJson.Quote(type) + ",\"target\":\"window\"}");

                Assert.That(message, Is.InstanceOf<IgnoredMessage>(), "type=" + type + " → " + Describe(message));
            }
        }

        [Test]
        public void Parse_ReturnsInvalidWithoutThrowing_ForEveryProperPrefixOfPointMessage()
        {
            const string message = "{\"type\":\"point\",\"target\":\"window\"}";
            for (var length = 0; length < message.Length; length++)
            {
                var prefix = message.Substring(0, length);
                BrainMessage result = null;
                Assert.DoesNotThrow(() => result = BrainProtocol.Parse(prefix), "prefix: " + prefix);
                Assert.That(result, Is.InstanceOf<InvalidMessage>(), "prefix: " + prefix + " → " + Describe(result));
            }
        }

        // ---- 理由の文字列（警告の鍵） ----

        [Test]
        public void Reason_IsBoundedAndHoldsAtMost40CharactersOfRawValue_WhenPointTargetIsHuge()
        {
            var huge = TestJson.Quote(new string('Q', 100000));

            foreach (var reason in new[] { PointReason(huge), SayPointProblem(huge) })
            {
                Assert.That(reason.Length, Is.LessThanOrEqualTo(MaxReasonLength), reason.Substring(0, Math.Min(200, reason.Length)));
                Assert.That(reason.Contains(new string('Q', 41)), Is.False, "生の値を 40 文字より多く含む");
            }
        }

        [Test]
        public void Reason_IsBounded_WhenPointTargetIsHugeNonStringValue()
        {
            var hugeArray = "[" + string.Join(",", Enumerable.Repeat("\"QQQQQQQQQQ\"", 10000)) + "]";
            var hugeObject = "{" + string.Join(",", Enumerable.Range(0, 10000).Select(i => "\"k" + i + "\":\"QQQQQQQQQQ\"")) + "}";

            foreach (var literal in new[] { hugeArray, hugeObject })
            {
                foreach (var reason in new[] { PointReason(literal), SayPointProblem(literal) })
                {
                    Assert.That(reason.Length, Is.LessThanOrEqualTo(MaxReasonLength), reason.Substring(0, Math.Min(200, reason.Length)));
                    Assert.That(reason.Contains("QQQQQQQQQQ"), Is.False, "文字列でない値の中身が理由に入っている");
                }
            }
        }

        [Test]
        public void Reason_IsSameString_WhenSamePointInputIsParsedAgain()
        {
            foreach (var literal in BadTargetLiterals.Concat(new[] { TestJson.Quote(new string('Q', 5000)) }))
            {
                Assert.That(PointReason(literal), Is.EqualTo(PointReason(literal)), "point " + Visible(literal));
                Assert.That(SayPointProblem(literal), Is.EqualTo(SayPointProblem(literal)), "say.point " + Visible(literal));
            }
        }

        [Test]
        public void Reason_Differs_WhenUnusablePointTargetsDifferWithinFirst40Characters()
        {
            var stem = new string('Q', 39);
            var pairs = new[]
            {
                new[] { "Window", "WINDOW" },
                new[] { "none ", " none" },
                new[] { "a", "b" },
                new[] { stem + "1" + new string('Z', 20), stem + "2" + new string('Z', 20) },
            };

            foreach (var pair in pairs)
            {
                var left = TestJson.Quote(pair[0]);
                var right = TestJson.Quote(pair[1]);

                Assert.That(PointReason(left), Is.Not.EqualTo(PointReason(right)), "point: " + pair[0] + " / " + pair[1]);
                Assert.That(SayPointProblem(left), Is.Not.EqualTo(SayPointProblem(right)), "say.point: " + pair[0] + " / " + pair[1]);
            }
        }

        [Test]
        public void Reason_DiffersFromLook_WhenSamePointAndLookTargetsAreUnusable()
        {
            var pointReason = PointReason("\"Window\"");
            var lookMessage = BrainProtocol.Parse("{\"type\":\"look\",\"target\":\"Window\"}");
            Assert.That(lookMessage, Is.InstanceOf<InvalidMessage>(), Describe(lookMessage));

            Assert.That(pointReason, Is.Not.EqualTo(((InvalidMessage)lookMessage).Reason), "指す先と見る先の誤りは種類で区別できる");
        }

        // ---- say の point ----

        [Test]
        public void SayMessage_HasNoPoint_WhenConstructedWithoutPoint()
        {
            var say = new SayMessage(1, 2, "text", false, null, null, "happy", "wave", look: LookTargetKind.Window);

            Assert.That(say.Point, Is.Null);
        }

        [Test]
        public void SayMessage_KeepsPoint_WhenGivenByName()
        {
            var say = new SayMessage(1, 2, "text", false, null, null, look: LookTargetKind.Window, point: PointTargetKind.Window);

            Assert.That(say.Point, Is.EqualTo(PointTargetKind.Window));
            Assert.That(say.Look, Is.EqualTo(LookTargetKind.Window));
        }

        [Test]
        public void Parse_ReturnsSayWithoutPointOrProblems_WhenSayPointIsMissingOrJsonNull()
        {
            foreach (var fields in new[] { null, "\"point\":null" })
            {
                var because = fields ?? "フィールドなし";
                var say = ParseSay(SayJson(fields));

                AssertSayFieldsIntact(say, because);
                Assert.That(say.Point, Is.Null, because);
                Assert.That(say.Problems, Is.Empty, because);
            }
        }

        [TestCaseSource(nameof(SayTargets))]
        public void Parse_KeepsPoint_WhenSayPointIsCursorOrWindow(string name, PointTargetKind expected)
        {
            var say = ParseSay(SayJson("\"point\":" + TestJson.Quote(name)));

            AssertSayFieldsIntact(say, name);
            Assert.That(say.Point, Is.EqualTo(expected));
            Assert.That(say.Problems, Is.Empty);
        }

        [Test]
        public void Parse_KeepsPoint_WhenSayHasNoAudio()
        {
            var say = ParseSay("{\"type\":\"say\",\"id\":1,\"turn\":1,\"text\":\"a\",\"point\":\"cursor\"}");

            Assert.That(say.HasAudio, Is.False);
            Assert.That(say.Point, Is.EqualTo(PointTargetKind.Cursor));
            Assert.That(say.Problems, Is.Empty);
        }

        [Test]
        public void Parse_KeepsPointAndLook_WhenSayHasBothForTheSameTarget()
        {
            var say = ParseSay(SayJson("\"expression\":\"happy\",\"look\":\"window\",\"point\":\"window\""));

            AssertSayFieldsIntact(say, "見る先と指す先");
            Assert.That(say.Point, Is.EqualTo(PointTargetKind.Window));
            Assert.That(say.Look, Is.EqualTo(LookTargetKind.Window));
            Assert.That(say.Expression, Is.EqualTo("happy"));
            Assert.That(say.Problems, Is.Empty);
        }

        [Test]
        public void Parse_DropsPointWithOneProblemButKeepsSayAndOtherCues_WhenSayPointIsNoneOrUnusable()
        {
            foreach (var literal in BadSayPointLiterals)
            {
                var because = "point=" + Visible(literal);
                var say = ParseSay(SayJson("\"expression\":\"happy\",\"look\":\"window\",\"point\":" + literal));

                AssertSayFieldsIntact(say, because);
                Assert.That(say.Point, Is.Null, because);
                Assert.That(say.Expression, Is.EqualTo("happy"), because);
                Assert.That(say.Look, Is.EqualTo(LookTargetKind.Window), because);
                Assert.That(say.Problems.Count, Is.EqualTo(1), because);
                Assert.That(say.Problems[0], Is.Not.Null.And.Not.Empty, because);
            }
        }

        [Test]
        public void Parse_ReportsEveryProblem_WhenSayPointAndLookAreBothUnusable()
        {
            var say = ParseSay(SayJson("\"expression\":\"happy\",\"look\":\"Window\",\"point\":\"Window\""));

            AssertSayFieldsIntact(say, "見る先と指す先が不正");
            Assert.That(say.Expression, Is.EqualTo("happy"));
            Assert.That(say.Look, Is.Null);
            Assert.That(say.Point, Is.Null);
            Assert.That(say.Problems.Count, Is.EqualTo(2));
            Assert.That(say.Problems[0], Is.Not.EqualTo(say.Problems[1]), "見る先と指す先の理由は種類で区別できる");
        }

        [Test]
        public void Parse_KeepsSayWithOneProblem_WhenSayPointIs100000Characters()
        {
            var say = ParseSay(SayJson("\"point\":" + TestJson.Quote(new string('Q', 100000))));

            AssertSayFieldsIntact(say, "長い文字列");
            Assert.That(say.Point, Is.Null);
            Assert.That(say.Problems.Count, Is.EqualTo(1));
        }

        // ---- say に motion と point の両方があるとき ----

        [TestCaseSource(nameof(SayTargets))]
        public void Parse_KeepsMotionAndDropsPointWithOneProblem_WhenSayHasBothMotionAndPoint(string name, PointTargetKind unused)
        {
            var say = ParseSay(SayJson("\"expression\":\"happy\",\"look\":\"window\",\"motion\":\"wave\",\"point\":" + TestJson.Quote(name)));

            AssertSayFieldsIntact(say, name);
            Assert.That(say.Motion, Is.EqualTo("wave"), name);
            Assert.That(say.Point, Is.Null, name);
            Assert.That(say.Expression, Is.EqualTo("happy"), name);
            Assert.That(say.Look, Is.EqualTo(LookTargetKind.Window), name);
            Assert.That(say.Problems.Count, Is.EqualTo(1), name);
            Assert.That(say.Problems[0], Is.Not.Null.And.Not.Empty, name);
        }

        [Test]
        public void Parse_KeepsHeldMotionAndDropsPoint_WhenSayHasHeldMotionAndPoint()
        {
            var say = ParseSay(SayJson("\"motion\":\"explain_b\",\"hold_at\":1.25,\"point\":\"cursor\""));

            AssertSayFieldsIntact(say, "保つモーションと指す先");
            Assert.That(say.Motion, Is.EqualTo("explain_b"));
            Assert.That(say.MotionHoldAt, Is.EqualTo(1.25d));
            Assert.That(say.Point, Is.Null);
            Assert.That(say.Problems.Count, Is.EqualTo(1));
        }

        // 使えないとして落とされる motion: 型が違う・名前の形が違う
        private static readonly object[] UnusableMotions =
        {
            new object[] { "数値", "5" },
            new object[] { "形の違う名前", "\"bad name!\"" },
        };

        private static readonly object[] UnusableMotionsWithSayTargets =
            (from object[] motion in UnusableMotions
             from object[] target in SayTargets
             select new object[] { motion[0], motion[1], target[0], target[1] }).ToArray();

        [TestCaseSource(nameof(UnusableMotionsWithSayTargets))]
        public void Parse_KeepsPointWithOnlyTheMotionProblem_WhenSayMotionIsUnusable(string label, string motionLiteral, string name, PointTargetKind expected)
        {
            var because = label + " / point=" + name;
            var say = ParseSay(SayJson("\"motion\":" + motionLiteral + ",\"point\":" + TestJson.Quote(name)));

            AssertSayFieldsIntact(say, because);
            Assert.That(say.Motion, Is.Null, because + "（使えない motion は落とす）");
            Assert.That(say.Point, Is.EqualTo(expected), because + "（使えない motion では指す先を捨てない）");
            Assert.That(say.Problems.Count, Is.EqualTo(1), because + " 問題: " + string.Join(" | ", say.Problems));
            Assert.That(say.Problems[0], Does.StartWith("say: motion"), because + "（問題は motion の 1 件だけ）");
        }

        [TestCaseSource(nameof(SayTargets))]
        public void Parse_KeepsPointWithoutProblems_WhenSayMotionIsJsonNull(string name, PointTargetKind expected)
        {
            var say = ParseSay(SayJson("\"motion\":null,\"point\":" + TestJson.Quote(name)));

            AssertSayFieldsIntact(say, name);
            Assert.That(say.Motion, Is.Null, name);
            Assert.That(say.Point, Is.EqualTo(expected), name + "（null の motion は motion が無いのと同じ）");
            Assert.That(say.Problems, Is.Empty, name);
        }
    }
}
