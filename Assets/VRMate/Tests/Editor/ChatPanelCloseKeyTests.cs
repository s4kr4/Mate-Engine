using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ChatPanelCloseKey は、毎フレーム OnFrame(Esc が押されたか, IME の変換中の文字列) を受け、そのフレームに Esc が押され、
    /// IME の変換中でなく（変換中の文字列が null か空）、チャット画面が開いているときだけ、IChatPanel.Close を 1 回呼んで true を返す。
    /// それ以外のフレームでは何も呼ばず false を返す。変換中の Esc は変換の取り消しに使われるので、画面を閉じない。
    /// 開閉は Esc のフレームごとに IsOpen で読み、Esc が押されていないフレームでは IsOpen を読まない（毎フレーム画面を探させない）。
    /// 偽の panel で開閉の状態を持ち、IsOpen を読んだ回数と Close・Open の呼び出しを数えて確かめる。
    /// </summary>
    public class ChatPanelCloseKeyTests
    {
        /// <summary>開閉の状態を持ち、IsOpen を読んだ回数と Close・Open の呼び出しを数える panel。Close で閉じるかどうかは closes で決める（見つからない画面を表す）。</summary>
        private sealed class FakePanel : IChatPanel
        {
            private readonly bool _closes;
            private bool _shown;

            public FakePanel(bool isOpen, bool closes = true)
            {
                _shown = isOpen;
                _closes = closes;
            }

            /// <summary>画面が今開いているか。テストから手で開け閉めする（IsOpen を読んだ回数には数えない）。</summary>
            public bool Shown
            {
                get => _shown;
                set => _shown = value;
            }

            public bool IsOpen
            {
                get
                {
                    IsOpenReads++;
                    return _shown;
                }
            }

            /// <summary>IsOpen を読んだ回数。</summary>
            public int IsOpenReads { get; private set; }

            /// <summary>Close が呼ばれた回数。</summary>
            public int CloseCalls { get; private set; }

            /// <summary>閉じているときに Close が呼ばれた回数。</summary>
            public int CloseCallsWhileClosed { get; private set; }

            /// <summary>Open が呼ばれた回数。</summary>
            public int OpenCalls { get; private set; }

            public void Open()
            {
                OpenCalls++;
            }

            public void Close()
            {
                CloseCalls++;
                if (!_shown)
                {
                    CloseCallsWhileClosed++;
                }

                if (_closes)
                {
                    _shown = false;
                }
            }

            public string Describe()
            {
                return "（Close " + CloseCalls + " 回・閉じているときの Close " + CloseCallsWhileClosed + " 回・Open " + OpenCalls + " 回・IsOpen の読み取り "
                    + IsOpenReads + " 回・今は" + (_shown ? "開いている" : "閉じている") + "）";
            }
        }

        /// <summary>code の文字を並べた文字列。見えない文字・サロゲートは、ソースに生のまま埋め込まずにこれで作る。</summary>
        private static string Chars(params int[] codes)
        {
            return new string(codes.Select(code => (char)code).ToArray());
        }

        private static string Escape(string text)
        {
            if (text == null)
            {
                return "null";
            }

            // 制御文字・サロゲート・ASCII でない文字は \uXXXX で表す（失敗メッセージとテスト結果の XML に生のまま載せない）
            var escaped = new System.Text.StringBuilder();
            foreach (var c in text)
            {
                if (c == '\\')
                {
                    escaped.Append("\\\\");
                }
                else if (c < 0x20 || c > 0x7E)
                {
                    escaped.Append("\\u").Append(((int)c).ToString("X4"));
                }
                else
                {
                    escaped.Append(c);
                }
            }

            return "\"" + escaped + "\"";
        }

        /// <summary>IME の変換中を表す、1 文字以上の変換中の文字列（ASCII・全角・空白だけ・サロゲートペア）。</summary>
        private static IEnumerable<TestCaseData> ComposingStrings(string testName)
        {
            yield return new TestCaseData("a").SetName(testName + "(ASCII 1 文字)");
            yield return new TestCaseData("nihon").SetName(testName + "(ASCII の読み)");
            yield return new TestCaseData("にほんご").SetName(testName + "(全角のかな)");
            yield return new TestCaseData("日本語").SetName(testName + "(全角の漢字)");
            yield return new TestCaseData(" ").SetName(testName + "(半角の空白 1 つ)");
            yield return new TestCaseData(Chars(0x3000)).SetName(testName + "(全角の空白 1 つ)");
            yield return new TestCaseData(Chars(0x20, 0x3000, 0x20)).SetName(testName + "(空白だけ)");
            yield return new TestCaseData(Chars(0xD83D, 0xDE00)).SetName(testName + "(サロゲートペア 1 文字)");
            yield return new TestCaseData("えがお" + Chars(0xD83D, 0xDE00)).SetName(testName + "(かなとサロゲートペア)");
        }

        // ---- コンストラクタ ----

        /// <summary>panel が null なら ArgumentNullException を出す。</summary>
        [Test]
        public void Constructor_ThrowsArgumentNullException_WhenPanelIsNull()
        {
            Assert.Throws<ArgumentNullException>(() => new ChatPanelCloseKey(null));
        }

        /// <summary>作っただけでは、開いている画面を閉じない。</summary>
        [Test]
        public void Constructor_DoesNotClose()
        {
            var panel = new FakePanel(isOpen: true);

            new ChatPanelCloseKey(panel);

            Assert.That(panel.CloseCalls, Is.Zero, panel.Describe());
            Assert.That(panel.OpenCalls, Is.Zero, panel.Describe());
        }

        // ---- 開いていて、Esc が押され、変換中でないとき ----

        /// <summary>チャット画面が開いていて、Esc が押され、IME の変換中でないとき、チャット画面を 1 回閉じ、true を返す。</summary>
        [Test]
        public void OnFrame_ClosesOnceAndReturnsTrue_WhenOpenAndEscapeIsDownAndNotComposing()
        {
            var panel = new FakePanel(isOpen: true);
            var closeKey = new ChatPanelCloseKey(panel);

            var closed = closeKey.OnFrame(true, null);

            Assert.That(closed, Is.True, panel.Describe());
            Assert.That(panel.CloseCalls, Is.EqualTo(1), panel.Describe());
            Assert.That(panel.Shown, Is.False, panel.Describe());
            Assert.That(panel.OpenCalls, Is.Zero, "閉じるときに Open() を呼んだ: " + panel.Describe());
        }

        // ---- Esc が押されていないフレーム ----

        private static IEnumerable<TestCaseData> FramesWithoutEscape()
        {
            const string name = "OnFrame_DoesNotCloseAndReturnsFalse_WhenEscapeIsNotDown";
            foreach (var open in new[] { true, false })
            {
                var state = open ? "開いている" : "閉じている";
                yield return new TestCaseData(open, null).SetName(name + "(" + state + "・変換中の文字列が null)");
                yield return new TestCaseData(open, string.Empty).SetName(name + "(" + state + "・変換中の文字列が空)");
                yield return new TestCaseData(open, "にほんご").SetName(name + "(" + state + "・変換中)");
                yield return new TestCaseData(open, Chars(0x3000)).SetName(name + "(" + state + "・全角の空白だけを変換中)");
            }
        }

        /// <summary>Esc が押されていないフレームでは、開いていても閉じていても、変換中でもそうでなくても、閉じず false を返す。</summary>
        [TestCaseSource(nameof(FramesWithoutEscape))]
        public void OnFrame_DoesNotCloseAndReturnsFalse_WhenEscapeIsNotDown(bool open, string composition)
        {
            var panel = new FakePanel(isOpen: open);
            var closeKey = new ChatPanelCloseKey(panel);

            var results = Enumerable.Range(0, 5).Select(_ => closeKey.OnFrame(false, composition)).ToList();

            Assert.That(results, Is.All.False, "変換中の文字列 " + Escape(composition) + " で true を返した: " + panel.Describe());
            Assert.That(panel.CloseCalls, Is.Zero, "変換中の文字列 " + Escape(composition) + " で Close() を呼んだ: " + panel.Describe());
            Assert.That(panel.OpenCalls, Is.Zero, panel.Describe());
            Assert.That(panel.Shown, Is.EqualTo(open), panel.Describe());
        }

        /// <summary>Esc が押されていないフレームでは、開いていても閉じていても、変換中でもそうでなくても、IsOpen を読まない（毎フレーム呼ばれるので、画面を探させない）。</summary>
        [TestCaseSource(nameof(FramesWithoutEscape))]
        public void OnFrame_DoesNotReadIsOpen_WhenEscapeIsNotDown(bool open, string composition)
        {
            var panel = new FakePanel(isOpen: open);
            var closeKey = new ChatPanelCloseKey(panel);

            for (var i = 0; i < 5; i++)
            {
                closeKey.OnFrame(false, composition);
            }

            Assert.That(panel.IsOpenReads, Is.Zero, "変換中の文字列 " + Escape(composition) + " で IsOpen を読んだ: " + panel.Describe());
        }

        // ---- 閉じているとき ----

        /// <summary>チャット画面が閉じているとき、Esc が押されても Close を呼ばず false を返す（変換中の文字列が null でも空でも）。</summary>
        [TestCase(null)]
        [TestCase("")]
        public void OnFrame_DoesNotCallCloseAndReturnsFalse_WhenClosed(string composition)
        {
            var panel = new FakePanel(isOpen: false);
            var closeKey = new ChatPanelCloseKey(panel);

            var results = Enumerable.Range(0, 3).Select(_ => closeKey.OnFrame(true, composition)).ToList();

            Assert.That(results, Is.All.False, "変換中の文字列 " + Escape(composition) + " で true を返した: " + panel.Describe());
            Assert.That(panel.CloseCalls, Is.Zero, "閉じている画面に Close() を呼んだ: " + panel.Describe());
            Assert.That(panel.OpenCalls, Is.Zero, "閉じている画面に Open() を呼んだ: " + panel.Describe());
        }

        // ---- IME の変換中 ----

        private static IEnumerable<TestCaseData> ComposingWhileOpen()
        {
            return ComposingStrings("OnFrame_DoesNotCloseAndReturnsFalse_WhileComposing");
        }

        /// <summary>IME の変換中（変換中の文字列が 1 文字以上。空白だけ・全角文字・サロゲートペアを含む）は、開いていて Esc が押されても閉じず false を返す。</summary>
        [TestCaseSource(nameof(ComposingWhileOpen))]
        public void OnFrame_DoesNotCloseAndReturnsFalse_WhileComposing(string composition)
        {
            var panel = new FakePanel(isOpen: true);
            var closeKey = new ChatPanelCloseKey(panel);

            var closed = closeKey.OnFrame(true, composition);

            Assert.That(closed, Is.False, "変換中の文字列 " + Escape(composition) + " で true を返した: " + panel.Describe());
            Assert.That(panel.CloseCalls, Is.Zero, "変換中の文字列 " + Escape(composition) + " で Close() を呼んだ: " + panel.Describe());
            Assert.That(panel.Shown, Is.True, panel.Describe());
        }

        private static IEnumerable<TestCaseData> ComposingThenEnded()
        {
            return ComposingStrings("OnFrame_Closes_OnEscapeAfterCompositionEnds");
        }

        /// <summary>変換中の Esc で閉じなかった後でも、変換中の文字列が空になったフレームの Esc では閉じる（変換中だったことを覚えておかない）。</summary>
        [TestCaseSource(nameof(ComposingThenEnded))]
        public void OnFrame_Closes_OnEscapeAfterCompositionEnds(string composition)
        {
            var panel = new FakePanel(isOpen: true);
            var closeKey = new ChatPanelCloseKey(panel);

            var whileComposing = closeKey.OnFrame(true, composition);
            closeKey.OnFrame(false, composition);
            closeKey.OnFrame(false, string.Empty);
            var afterComposition = closeKey.OnFrame(true, string.Empty);

            Assert.That(whileComposing, Is.False, "変換中の文字列 " + Escape(composition) + " で true を返した: " + panel.Describe());
            Assert.That(afterComposition, Is.True, "変換が終わった後の Esc で true を返さなかった: " + panel.Describe());
            Assert.That(panel.CloseCalls, Is.EqualTo(1), panel.Describe());
        }

        // ---- 変換中の文字列が null・空 ----

        /// <summary>変換中の文字列が null でも空文字でも、変換中でないものとして扱い、開いていて Esc が押されれば閉じて true を返す。</summary>
        [TestCase(null)]
        [TestCase("")]
        public void OnFrame_TreatsNullAndEmptyCompositionAsNotComposing(string composition)
        {
            var panel = new FakePanel(isOpen: true);
            var closeKey = new ChatPanelCloseKey(panel);

            var closed = closeKey.OnFrame(true, composition);

            Assert.That(closed, Is.True, "変換中の文字列 " + Escape(composition) + " で true を返さなかった: " + panel.Describe());
            Assert.That(panel.CloseCalls, Is.EqualTo(1), "変換中の文字列 " + Escape(composition) + ": " + panel.Describe());
        }

        // ---- 開閉はフレームごとに読む ----

        /// <summary>1 回目の Esc で閉じた後、IsOpen が false になった画面では次の Esc で Close を呼ばず、手で開き直された後の Esc ではまた閉じる。</summary>
        [Test]
        public void OnFrame_ReadsIsOpenOnEachEscapeFrame()
        {
            var panel = new FakePanel(isOpen: true);
            var closeKey = new ChatPanelCloseKey(panel);

            var first = closeKey.OnFrame(true, null);
            var second = closeKey.OnFrame(true, null);
            var closeCallsWhileClosed = panel.CloseCalls;
            panel.Shown = true;
            var afterReopened = closeKey.OnFrame(true, null);

            Assert.That(first, Is.True, panel.Describe());
            Assert.That(second, Is.False, "閉じた後の Esc で true を返した: " + panel.Describe());
            Assert.That(closeCallsWhileClosed, Is.EqualTo(1), "閉じた後の Esc で Close() を呼んだ: " + panel.Describe());
            Assert.That(afterReopened, Is.True, "手で開き直された後の Esc で true を返さなかった: " + panel.Describe());
            Assert.That(panel.CloseCalls, Is.EqualTo(2), panel.Describe());
            Assert.That(panel.CloseCallsWhileClosed, Is.Zero, panel.Describe());
        }

        /// <summary>Close しても IsOpen が true のままの画面（見つからない画面）では、Esc のフレームのたびに Close を 1 回ずつ呼んで true を返し、Esc の無いフレームでは呼ばない。</summary>
        [Test]
        public void OnFrame_CallsCloseOnEachEscapeFrame_WhenPanelStaysOpen()
        {
            var panel = new FakePanel(isOpen: true, closes: false);
            var closeKey = new ChatPanelCloseKey(panel);

            var results = new List<bool>();
            for (var i = 0; i < 3; i++)
            {
                results.Add(closeKey.OnFrame(true, null));
                closeKey.OnFrame(false, null);
            }

            Assert.That(results, Is.All.True, panel.Describe());
            Assert.That(panel.CloseCalls, Is.EqualTo(3), panel.Describe());
        }

        /// <summary>
        /// Esc の無いフレーム・変換中の Esc・閉じているときの Esc・手で開き直した後の Esc が混ざって続いても、
        /// Close は「Esc が押され、変換中でなく、開いている」フレームでだけ 1 回ずつ呼ばれ、閉じているときには呼ばれない。
        /// </summary>
        [Test]
        public void OnFrame_ClosesOnlyOnQualifyingFrames_InAMixedSequence()
        {
            var panel = new FakePanel(isOpen: true);
            var closeKey = new ChatPanelCloseKey(panel);

            var results = new List<bool>
            {
                closeKey.OnFrame(false, null),
                closeKey.OnFrame(false, "にほ"),
                closeKey.OnFrame(true, "にほ"),
                closeKey.OnFrame(false, string.Empty),
                closeKey.OnFrame(true, string.Empty),
                closeKey.OnFrame(true, null),
                closeKey.OnFrame(false, null),
            };
            panel.Shown = true;
            results.Add(closeKey.OnFrame(true, Chars(0xD83D, 0xDE00)));
            results.Add(closeKey.OnFrame(true, null));
            results.Add(closeKey.OnFrame(true, null));

            Assert.That(results, Is.EqualTo(new[] { false, false, false, false, true, false, false, false, true, false }), panel.Describe());
            Assert.That(panel.CloseCalls, Is.EqualTo(2), panel.Describe());
            Assert.That(panel.CloseCallsWhileClosed, Is.Zero, panel.Describe());
            Assert.That(panel.OpenCalls, Is.Zero, panel.Describe());
        }
    }
}
