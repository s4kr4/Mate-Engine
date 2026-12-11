using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ツールのタグの中身（ToolMarks.Tags）。返事の吹き出しの本文の下に、背景つきの部品として並ぶ。
    /// 成功した呼び出しのラベルは「表示名」、失敗は「表示名（失敗）」で Ok が false になり、タグは呼んだ順に並ぶ。
    /// 表示名は自分で持つ対応表から、名前が序数比較で完全一致したときだけ付く。表に無い名前と null は「ツール」／「ツール（失敗）」になり、
    /// 届いた名前の文字列はどのラベルにも現れない。表示名と成否が同じ呼び出しは最初に現れた位置の 1 つにまとめ、2 回以上ならラベルの末尾に
    /// 「 ×N」（失敗は「（失敗）×N」）を付ける。N は文化に依存しない ASCII の数字で、桁区切りを入れない。
    /// どのラベルも、改行・「&lt;」・「*」・「#」・「~」を含まない。
    /// 対応表の表示名は全件を写さず、代表で確かめる。
    /// </summary>
    public class ToolMarksTests
    {
        private const string Unknown = "ツール";
        private const string FailedSuffix = "（失敗）";

        private static IReadOnlyList<ToolTag> Tags(params (string Name, bool Ok)[] calls)
        {
            var list = calls.Select(call => new ToolCall(call.Name, call.Ok)).ToList();
            return ToolMarks.Tags(list);
        }

        private static ToolTag Tag(string label, bool ok)
        {
            return new ToolTag(label, ok);
        }

        /// <summary>タグの並びを、ラベルと成否が読める 1 行にする（失敗の印は「!」）。</summary>
        private static string Describe(IReadOnlyList<ToolTag> tags)
        {
            if (ReferenceEquals(tags, null))
            {
                return "null";
            }

            return "[" + string.Join(", ", tags.Select(tag => ReferenceEquals(tag, null) ? "null" : Visible(tag.Label) + (tag.Ok ? string.Empty : "!"))) + "]";
        }

        private static void ExpectTags(IReadOnlyList<ToolTag> actual, ToolTag[] expected, string context)
        {
            Assert.That(actual, Is.Not.Null, context + ": null を返した");
            var message = context + ": 実際 " + Describe(actual) + "・期待 " + Describe(expected);
            Assert.That(actual.Count, Is.EqualTo(expected.Length), message + "（件数）");
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.That(actual[i], Is.Not.Null, message + "（" + i + " 番目が null）");
                Assert.That(actual[i].Label, Is.EqualTo(expected[i].Label), message + "（" + i + " 番目のラベル）");
                Assert.That(actual[i].Ok, Is.EqualTo(expected[i].Ok), message + "（" + i + " 番目の成否）");
            }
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

        // 対応表にある名前のすべて（表示名は代表だけを下のテストで確かめる）
        private static readonly string[] NamesInTable =
        {
            "current_time",
            "google__calendar_list_events",
            "google__calendar_list_calendars",
            "google__calendar_create_event",
            "reminder_set",
            "reminder_list",
            "reminder_cancel",
            "reminder_reschedule",
            "memory_save",
            "memory_search",
            "conversation_search",
            "conversation_summary",
            "file_list",
            "file_read",
            "file_write",
            "skill_read",
            "show_document",
            "web__search",
        };

        // 対応表に無い名前。表の名前と見た目や意味が近いもの（大文字違い・前後の空白・全角・ゼロ幅・区切りの違い・表示名そのもの）と、
        // 改行やタグや Markdown の記号を含むもの
        private static readonly string[] NamesNotInTable =
        {
            "",
            " ",
            "current_time ",
            " current_time",
            "\tcurrent_time",
            "current_time\n",
            "\ncurrent_time",
            "current_time\r\n",
            "Current_time",
            "CURRENT_TIME",
            "Web__search",
            "current-time",
            "currenttime",
            "current_time" + (char)0x200B,
            (char)0xFEFF + "current_time",
            "current_time" + (char)0x00A0,
            "ｃｕｒｒｅｎｔ＿ｔｉｍｅ",
            "current_time" + (char)0,
            "web_search",
            "web__Search",
            "web__search__",
            "mcp__github__search_issues",
            "時刻",
            "Web 検索",
            "ツール",
            "Web 検索（失敗）",
            "a\nb",
            "a\rb",
            "a" + (char)0x0085 + "b",
            "a" + (char)0x2028 + "b",
            "a" + (char)0x2029 + "b",
            "<b>current_time</b>",
            "<color=red>x</color>",
            "<size=200%>x",
            "</i>",
            "**current_time**",
            "**",
            "# 見出し",
            "~~取り消し~~",
            (char)0x202E + "emit_time",
            "current_time" + (char)0x202E,
        };

        // 改行として表示されうる文字と、吹き出しの変換器が Markdown・リッチテキストとして扱う記号
        private static readonly char[] Forbidden = { '\n', '\r', (char)0x0085, (char)0x2028, (char)0x2029, '\v', '\f', '<', '*', '#', '~' };

        private static void AssertLabelsAreSafe(IReadOnlyList<ToolTag> tags, string context)
        {
            Assert.That(tags, Is.Not.Null, context + ": null を返した");
            foreach (var tag in tags)
            {
                Assert.That(tag, Is.Not.Null, context + ": null のタグがある: " + Describe(tags));
                Assert.That(string.IsNullOrEmpty(tag.Label), Is.False, context + ": ラベルが空のタグがある: " + Describe(tags));
                Assert.That(tag.Label.IndexOfAny(Forbidden), Is.EqualTo(-1), context + ": ラベルが改行か < * # ~ を含む: " + Visible(tag.Label));
            }
        }

        // ---- 成功と失敗のラベル ----

        /// <summary>成功した呼び出しは、ラベルが表示名（対応表から）で Ok が true のタグになる。</summary>
        [TestCase("current_time", "時刻")]
        [TestCase("reminder_set", "リマインド登録")]
        [TestCase("web__search", "Web 検索")]
        [TestCase("file_write", "ファイルに書く")]
        public void Tags_LabelsSucceededCallWithDisplayName(string name, string expected)
        {
            ExpectTags(Tags((name, true)), new[] { Tag(expected, true) }, name);
        }

        /// <summary>失敗した呼び出しは、ラベルが「表示名（失敗）」で Ok が false のタグになる。</summary>
        [TestCase("current_time", "時刻（失敗）")]
        [TestCase("reminder_set", "リマインド登録（失敗）")]
        [TestCase("web__search", "Web 検索（失敗）")]
        public void Tags_LabelsFailedCallWithFailedSuffix(string name, string expected)
        {
            ExpectTags(Tags((name, false)), new[] { Tag(expected, false) }, name);
        }

        /// <summary>タグは呼んだ順に並ぶ。</summary>
        [Test]
        public void Tags_AreInCallOrder()
        {
            ExpectTags(
                Tags(("current_time", true), ("reminder_set", false), ("web__search", true)),
                new[] { Tag("時刻", true), Tag("リマインド登録（失敗）", false), Tag("Web 検索", true) },
                "時刻 → リマインド登録 → Web 検索");
            ExpectTags(
                Tags(("web__search", true), ("reminder_set", false), ("current_time", true)),
                new[] { Tag("Web 検索", true), Tag("リマインド登録（失敗）", false), Tag("時刻", true) },
                "Web 検索 → リマインド登録 → 時刻");
        }

        // ---- 表に無い名前と null ----

        /// <summary>名前が null の呼び出しは、ラベルが「ツール」（失敗は「ツール（失敗）」）のタグになる。</summary>
        [Test]
        public void Tags_LabelsNullNameAsTool()
        {
            ExpectTags(Tags((null, true)), new[] { Tag(Unknown, true) }, "成功");
            ExpectTags(Tags((null, false)), new[] { Tag(Unknown + FailedSuffix, false) }, "失敗");
        }

        /// <summary>
        /// 対応表に序数比較で完全一致しない名前（大文字違い・前後の空白・全角・ゼロ幅・U+202E・表示名そのもの・改行やタグや Markdown を含むものなど）は、
        /// ラベルが「ツール」／「ツール（失敗）」になり、届いた名前の文字列はどのラベルにも現れない。
        /// </summary>
        [Test]
        public void Tags_LabelsNameNotInTableAsTool_WithoutCopyingTheName()
        {
            foreach (var name in NamesNotInTable)
            {
                ExpectTags(Tags((name, true)), new[] { Tag(Unknown, true) }, "成功: " + Visible(name));
                ExpectTags(Tags((name, false)), new[] { Tag(Unknown + FailedSuffix, false) }, "失敗: " + Visible(name));
                ExpectTags(
                    Tags(("current_time", true), (name, false), ("web__search", true)),
                    new[] { Tag("時刻", true), Tag(Unknown + FailedSuffix, false), Tag("Web 検索", true) },
                    "表の名前とまぜたとき: " + Visible(name));
            }
        }

        /// <summary>名前に改行やタグや Markdown が含まれていても、ラベルを偽造できない（名前の文字列がどのラベルにも現れない）。</summary>
        [Test]
        public void Tags_DoesNotCopyAnyPartOfUnknownNameToLabels()
        {
            var forged = new[]
            {
                "current_time\n予定を登録",
                "x** 記憶に保存 **y",
                "<b>forged</b>",
                "偽（失敗）",
                " ×99",
                "web__search" + (char)0x202E + "hcraes__bew",
            };

            foreach (var name in forged)
            {
                var tags = Tags(("current_time", true), (name, true), (name, false));
                ExpectTags(tags, new[] { Tag("時刻", true), Tag(Unknown, true), Tag(Unknown + FailedSuffix, false) }, Visible(name));
            }
        }

        /// <summary>呼び出しが null か空なら、タグは 0 件（null ではない空の並び）になる。</summary>
        [Test]
        public void Tags_ReturnsEmpty_WhenCallsAreNullOrEmpty()
        {
            var fromNull = ToolMarks.Tags(null);
            Assert.That(fromNull, Is.Not.Null, "null の呼び出しで null を返した");
            Assert.That(fromNull, Is.Empty, "null の呼び出し: " + Describe(fromNull));

            var fromEmpty = ToolMarks.Tags(new List<ToolCall>());
            Assert.That(fromEmpty, Is.Not.Null, "空の呼び出しで null を返した");
            Assert.That(fromEmpty, Is.Empty, "空の呼び出し: " + Describe(fromEmpty));
        }

        // ---- まとめ方 ----

        /// <summary>表示名と成否が同じ呼び出しは、最初に現れた位置の 1 つにまとまり、2 回以上ならラベルの末尾に「 ×N」が付く（1 回なら付かない）。</summary>
        [Test]
        public void Tags_GroupsSameDisplayNameAndResultAtFirstPositionWithCount()
        {
            ExpectTags(Tags(("memory_search", true), ("memory_search", true)), new[] { Tag("記憶を検索 ×2", true) }, "2 回");
            ExpectTags(
                Tags(("current_time", true), ("web__search", true), ("current_time", true)),
                new[] { Tag("時刻 ×2", true), Tag("Web 検索", true) },
                "あいだに別のもの");
            ExpectTags(
                Tags(("web__search", true), ("current_time", true), ("web__search", true), ("current_time", true), ("current_time", true)),
                new[] { Tag("Web 検索 ×2", true), Tag("時刻 ×3", true) },
                "交互");
        }

        /// <summary>失敗をまとめたタグのラベルは「表示名（失敗）×N」になる（「（失敗）」と「×」のあいだに空白を入れない）。</summary>
        [Test]
        public void Tags_PutsCountAfterFailedSuffix_ForGroupedFailures()
        {
            ExpectTags(Tags(("web__search", false), ("web__search", false)), new[] { Tag("Web 検索（失敗）×2", false) }, "2 回");
            ExpectTags(
                Tags(("reminder_set", false), ("current_time", true), ("reminder_set", false), ("reminder_set", false)),
                new[] { Tag("リマインド登録（失敗）×3", false), Tag("時刻", true) },
                "3 回");
        }

        /// <summary>同じ名前でも成否が違えば別のタグになり、それぞれ最初に現れた位置に並ぶ。</summary>
        [Test]
        public void Tags_KeepsSeparateTags_WhenResultDiffers()
        {
            ExpectTags(Tags(("current_time", true), ("current_time", false)), new[] { Tag("時刻", true), Tag("時刻（失敗）", false) }, "成功 → 失敗");
            ExpectTags(
                Tags(("current_time", false), ("current_time", true), ("current_time", false)),
                new[] { Tag("時刻（失敗）×2", false), Tag("時刻", true) },
                "失敗 → 成功 → 失敗");
        }

        /// <summary>表に無い名前と null は、どちらも「ツール」として成否ごとにまとまる。</summary>
        [Test]
        public void Tags_GroupsCallsWithoutDisplayNameAsTool()
        {
            ExpectTags(Tags((null, true), ("mcp__a__b", true), ("", true)), new[] { Tag("ツール ×3", true) }, "成功 3 回");
            ExpectTags(Tags((null, false), ("x", false)), new[] { Tag("ツール（失敗）×2", false) }, "失敗 2 回");
            ExpectTags(
                Tags((null, true), (null, false), ("current_time", true), ("unknown", true)),
                new[] { Tag("ツール ×2", true), Tag("ツール（失敗）", false), Tag("時刻", true) },
                "成否と表の名前がまざる");
        }

        /// <summary>×N の数は、どの文化（CurrentCulture）でも ASCII の数字で、桁区切りを入れずに書く。</summary>
        [TestCase("fr-FR")]
        [TestCase("de-DE")]
        [TestCase("ar-SA")]
        [TestCase("fa-IR")]
        [TestCase("hi-IN")]
        public void Tags_WritesCountInAsciiDigitsWithoutGrouping_UnderAnyCulture(string cultureName)
        {
            CultureInfo target;
            try
            {
                target = CultureInfo.GetCultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
                Assert.Ignore("この環境に文化 " + cultureName + " が無い");
                return;
            }

            var thread = Thread.CurrentThread;
            var culture = thread.CurrentCulture;
            var uiCulture = thread.CurrentUICulture;
            try
            {
                thread.CurrentCulture = target;
                thread.CurrentUICulture = target;
                var calls = Enumerable.Repeat(("current_time", true), 1234).Concat(Enumerable.Repeat(((string)null, false), 12345)).ToArray();

                ExpectTags(Tags(calls), new[] { Tag("時刻 ×1234", true), Tag("ツール（失敗）×12345", false) }, cultureName);
            }
            finally
            {
                thread.CurrentCulture = culture;
                thread.CurrentUICulture = uiCulture;
            }
        }

        // ---- 量 ----

        /// <summary>呼び出しがどれだけ多くても、タグの数は表示名と成否の組の種類の数で、件数に比例しない。</summary>
        [Test]
        public void Tags_CountsKindsNotCalls_WhenThereAreManyCalls()
        {
            var calls = new List<(string, bool)>();
            for (var i = 0; i < 100000; i++)
            {
                switch (i % 4)
                {
                    case 0:
                        calls.Add(("current_time", true));
                        break;
                    case 1:
                        calls.Add(("mcp__tool_" + i, false));
                        break;
                    case 2:
                        calls.Add(("web__search", true));
                        break;
                    default:
                        calls.Add((null, true));
                        break;
                }
            }

            ExpectTags(
                Tags(calls.ToArray()),
                new[] { Tag("時刻 ×25000", true), Tag("ツール（失敗）×25000", false), Tag("Web 検索 ×25000", true), Tag("ツール ×25000", true) },
                "10 万件");
        }

        /// <summary>対応表のすべての名前を成功と失敗で呼び、表に無い名前もまぜると、タグは「表の件数 × 2 + 2」個で、ラベルはどれも違う。</summary>
        [Test]
        public void Tags_HasTableSizeTimesTwoPlusTwoKinds_WhenEveryKindIsCalled()
        {
            var calls = NamesInTable.SelectMany(name => new[] { (name, true), (name, false) })
                .Concat(new[] { ((string)null, true), ("unknown", false), ("other", true), ((string)null, false) })
                .ToArray();

            var tags = Tags(calls);

            Assert.That(tags.Count, Is.EqualTo(NamesInTable.Length * 2 + 2), Describe(tags));
            Assert.That(tags.Select(tag => tag.Label).Distinct().Count(), Is.EqualTo(tags.Count), "同じラベルのタグがある: " + Describe(tags));
            Assert.That(tags.Take(NamesInTable.Length * 2).Select(tag => tag.Ok), Is.EqualTo(NamesInTable.SelectMany(name => new[] { true, false })), "成否の並び: " + Describe(tags));
            Assert.That(tags.Count(tag => tag.Label == Unknown || tag.Label == Unknown + FailedSuffix), Is.Zero, "表の名前が「ツール」になった: " + Describe(tags.Take(NamesInTable.Length * 2).ToList()));
        }

        // ---- ラベルに入らない文字 ----

        /// <summary>どんな名前がまざっても、どのラベルも空でなく、改行（LF・CR・U+0085・U+2028・U+2029 など）・「&lt;」・「*」・「#」・「~」を含まない。</summary>
        [Test]
        public void Tags_LabelsNeverContainLineBreaksOrMarkup_ForAnyNames()
        {
            var names = NamesNotInTable.Concat(NamesInTable).Concat(new string[] { null }).ToList();
            foreach (var name in names)
            {
                foreach (var ok in new[] { true, false })
                {
                    AssertLabelsAreSafe(Tags((name, ok)), "1 件: " + Visible(name) + " " + ok);
                    AssertLabelsAreSafe(Tags((name, ok), (name, ok), ("current_time", !ok)), "まとめと混在: " + Visible(name) + " " + ok);
                }
            }

            var all = names.SelectMany(name => new[] { (name, true), (name, false), (name, true) }).ToArray();
            AssertLabelsAreSafe(Tags(all), "全部");
        }

        // ---- ToolCall と ToolTag ----

        /// <summary>ToolCall は作ったときの名前（null を含む）と成否をそのまま持つ。</summary>
        [Test]
        public void ToolCall_KeepsNameAndOk_WhenConstructed()
        {
            var named = new ToolCall("current_time", true);
            var nameless = new ToolCall(null, false);

            Assert.That(named.Name, Is.EqualTo("current_time"));
            Assert.That(named.Ok, Is.True);
            Assert.That(nameless.Name, Is.Null);
            Assert.That(nameless.Ok, Is.False);
        }

        /// <summary>ToolTag は作ったときのラベル（null・空を含む）と成否をそのまま持つ。</summary>
        [Test]
        public void ToolTag_KeepsLabelAndOk_WhenConstructed()
        {
            var tag = new ToolTag("Web 検索（失敗）×2", false);
            var nameless = new ToolTag(null, true);
            var empty = new ToolTag(string.Empty, false);

            Assert.That(tag.Label, Is.EqualTo("Web 検索（失敗）×2"));
            Assert.That(tag.Ok, Is.False);
            Assert.That(nameless.Label, Is.Null);
            Assert.That(nameless.Ok, Is.True);
            Assert.That(empty.Label, Is.EqualTo(string.Empty));
            Assert.That(empty.Ok, Is.False);
        }

        /// <summary>ToolTag は、ラベル（序数比較）と成否がどちらも同じときだけ等しく、等しいものはハッシュ値も同じになる。</summary>
        [Test]
        public void ToolTag_IsEqual_OnlyWhenLabelAndOkAreBothEqual()
        {
            var tag = new ToolTag("時刻", true);
            var same = new ToolTag("時" + "刻", true);

            Assert.That(tag.Equals(same), Is.True, "同じラベルと成否で Equals(ToolTag) が false");
            Assert.That(tag.Equals((object)same), Is.True, "同じラベルと成否で Equals(object) が false");
            Assert.That(tag.GetHashCode(), Is.EqualTo(same.GetHashCode()), "等しいのにハッシュ値が違う");
            Assert.That(new ToolTag(null, false).Equals(new ToolTag(null, false)), Is.True, "ラベルが null どうしで等しくない");

            var different = new[]
            {
                new ToolTag("時刻", false),
                new ToolTag("時刻（失敗）", true),
                new ToolTag("時刻 ", true),
                new ToolTag("時刻" + (char)0x200B, true),
                new ToolTag(null, true),
                new ToolTag(string.Empty, true),
            };
            foreach (var other in different)
            {
                Assert.That(tag.Equals(other), Is.False, "違うのに等しい: " + Visible(other.Label) + " " + other.Ok);
                Assert.That(tag.Equals((object)other), Is.False, "違うのに Equals(object) が true: " + Visible(other.Label) + " " + other.Ok);
            }

            Assert.That(tag.Equals((object)null), Is.False, "null と等しい");
            Assert.That(tag.Equals((object)"時刻"), Is.False, "文字列と等しい");
        }
    }
}
