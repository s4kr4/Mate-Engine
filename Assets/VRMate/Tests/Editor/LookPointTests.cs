using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 見る先の名前を画面上の 1 点に直す計算と、見るウィンドウの選び方。
    /// ウィンドウの矩形とアバターのウィンドウの描画領域は、デスクトップの座標（左上が原点、下が +y、
    /// 左や上のモニターは負）で受け取る。返す点は Unity の画面の座標（アバターの描画領域の左下が原点、上が +y）で、
    /// 描画領域の px を Unity の画面の大きさ（Screen.width・Screen.height）の比で直した値。
    /// </summary>
    public class LookPointTests
    {
        private static readonly ScreenPoint Cursor = new ScreenPoint(123.5, 456.25);
        private static readonly ScreenPoint Head = new ScreenPoint(640, 900);

        // アバターの描画領域。デスクトップの (100, 50) から (900, 650)、幅 800・高さ 600
        private static readonly DesktopRect Client = new DesktopRect(100, 50, 900, 650);
        private const double ClientWidth = 800;
        private const double ClientHeight = 600;

        // 比で直した点は割り算の順序で最後の桁が変わりうるので、相対誤差で比べる
        private const double RelativeTolerance = 1e-12;

        private static readonly DesktopRect Window = new DesktopRect(300, 150, 701, 450);

        private static WindowCandidate Candidate(
            DesktopRect? rect = null,
            bool isVisible = true,
            bool isMinimized = false,
            bool isCloaked = false,
            bool hasTitle = true,
            bool isTopLevel = true,
            bool isOwn = false,
            bool isShell = false,
            bool isTransparent = false,
            bool isMascot = false)
        {
            return new WindowCandidate(rect ?? Window, isVisible, isMinimized, isCloaked, hasTitle, isTopLevel, isOwn, isShell, isTransparent, isMascot);
        }

        // 選ばれうる大きさ（幅 200 以上・高さ 60 以上）で、矩形 1 つごとに位置を変えたもの
        private static DesktopRect Sized(int offset)
        {
            return new DesktopRect(offset, offset, offset + 300, offset + 100);
        }

        // 選ばれうる候補の後ろに置く候補
        private static readonly DesktopRect Behind = new DesktopRect(900, 800, 1200, 900);

        // 条件を 1 つだけ満たさない候補（大きさは下限以上）
        private static readonly (string because, WindowCandidate candidate)[] Unfit =
        {
            ("見えていない", Candidate(Sized(1), isVisible: false)),
            ("最小化", Candidate(Sized(2), isMinimized: true)),
            ("cloaked", Candidate(Sized(3), isCloaked: true)),
            ("題がない", Candidate(Sized(4), hasTitle: false)),
            ("最上位でない", Candidate(Sized(5), isTopLevel: false)),
            ("自分のウィンドウ", Candidate(Sized(6), isOwn: true)),
            ("デスクトップ・シェルのウィンドウ", Candidate(Sized(7), isShell: true)),
            ("実質的に透明", Candidate(Sized(8), isTransparent: true)),
            ("ほかのマスコットアプリ", Candidate(Sized(9), isMascot: true)),
        };

        // 幅か高さが正でない矩形（int の差があふれると正に見えるものを含む）
        private static readonly (string because, DesktopRect rect)[] NotPositiveRects =
        {
            ("右 < 左", new DesktopRect(500, 100, 400, 200)),
            ("下 < 上", new DesktopRect(100, 500, 200, 400)),
            ("幅が 0", new DesktopRect(100, 100, 100, 200)),
            ("高さが 0", new DesktopRect(100, 100, 200, 100)),
            ("幅も高さも 0", new DesktopRect(0, 0, 0, 0)),
            ("右が int の最小・左が最大", new DesktopRect(int.MaxValue, 0, int.MinValue, 10)),
            ("下が int の最小・上が最大", new DesktopRect(0, int.MaxValue, 10, int.MinValue)),
            ("左右が int の最大と最小で逆", new DesktopRect(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue)),
            ("int の差があふれると幅がちょうど 200 に見える逆向き", new DesktopRect(int.MaxValue - 99, 0, int.MinValue + 100, 100)),
            ("int の差があふれると高さがちょうど 60 に見える逆向き", new DesktopRect(0, int.MaxValue - 29, 300, int.MinValue + 30)),
        };

        private static void AssertPoint(ScreenPoint actual, double x, double y, string because = null)
        {
            Assert.That(actual.X, Is.EqualTo(x), because + " x");
            Assert.That(actual.Y, Is.EqualTo(y), because + " y");
        }

        private static void AssertRect(DesktopRect actual, DesktopRect expected, string because = null)
        {
            Assert.That(
                new[] { actual.Left, actual.Top, actual.Right, actual.Bottom },
                Is.EqualTo(new[] { expected.Left, expected.Top, expected.Right, expected.Bottom }),
                because);
        }

        private static DesktopRect Pick(IReadOnlyList<WindowCandidate> frontToBack, string because = null)
        {
            DesktopRect picked;
            Assert.That(LookPoint.TryPickWindow(frontToBack, out picked), Is.True, because);
            return picked;
        }

        private static void AssertNone(IReadOnlyList<WindowCandidate> frontToBack, string because = null)
        {
            DesktopRect picked;
            Assert.That(LookPoint.TryPickWindow(frontToBack, out picked), Is.False, because);
        }

        // ---- cursor・user ----

        [Test]
        public void Resolve_ReturnsCursor_WhenTargetIsCursor()
        {
            foreach (var window in new DesktopRect?[] { null, Window })
            {
                foreach (var client in new DesktopRect?[] { null, Client })
                {
                    var point = LookPoint.Resolve(LookTargetKind.Cursor, Cursor, Head, window, client, ClientWidth, ClientHeight);

                    AssertPoint(point, Cursor.X, Cursor.Y, "window=" + window.HasValue + " client=" + client.HasValue);
                }
            }
        }

        // 1:1 の大きさ・1:1 でない大きさ・正の有限の数でない大きさ
        private static readonly (double width, double height)[] AnyScreenSizes =
        {
            (ClientWidth, ClientHeight),
            (1000, 750),
            (600, 450),
            (1200, 400),
            (0, 0),
            (double.NaN, 600),
            (800, double.PositiveInfinity),
            (-800, -600),
        };

        // 描画領域が使えるもの・幅が 0 のもの・逆向きのもの・無いもの
        private static readonly DesktopRect?[] AnyClients =
        {
            Client,
            new DesktopRect(100, 50, 100, 650),
            new DesktopRect(900, 650, 100, 50),
            null,
        };

        [Test]
        public void Resolve_ReturnsCursorWhateverTheScreenSizeAndClientAre_WhenTargetIsCursor()
        {
            foreach (var (width, height) in AnyScreenSizes)
            {
                foreach (var client in AnyClients)
                {
                    var point = LookPoint.Resolve(LookTargetKind.Cursor, Cursor, Head, Window, client, width, height);

                    AssertPoint(point, Cursor.X, Cursor.Y, "screen=" + width + "x" + height + " client=" + client.HasValue);
                }
            }
        }

        [Test]
        public void Resolve_ReturnsHeadWhateverTheScreenSizeAndClientAre_WhenTargetIsUser()
        {
            foreach (var (width, height) in AnyScreenSizes)
            {
                foreach (var client in AnyClients)
                {
                    var point = LookPoint.Resolve(LookTargetKind.User, Cursor, Head, Window, client, width, height);

                    AssertPoint(point, Head.X, Head.Y, "screen=" + width + "x" + height + " client=" + client.HasValue);
                }
            }
        }

        [Test]
        public void Resolve_ReturnsHeadWhereverTheCursorIs_WhenTargetIsUser()
        {
            var cursors = new[] { Cursor, new ScreenPoint(0, 0), new ScreenPoint(-5000, 99999), Head };
            foreach (var cursor in cursors)
            {
                foreach (var window in new DesktopRect?[] { null, Window })
                {
                    var point = LookPoint.Resolve(LookTargetKind.User, cursor, Head, window, Client, ClientWidth, ClientHeight);

                    AssertPoint(point, Head.X, Head.Y, "cursor=(" + cursor.X + ", " + cursor.Y + ") window=" + window.HasValue);
                }
            }
        }

        // ---- window ----

        [Test]
        public void Resolve_ReturnsWindowCenterInUnityScreenCoordinates_WhenTargetIsWindow()
        {
            // 中心はデスクトップの (500.5, 300)。描画領域の左から 400.5、下（650）から 350 上
            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, Window, Client, ClientWidth, ClientHeight);

            AssertPoint(point, 400.5, 350);
        }

        [Test]
        public void Resolve_KeepsHalfPixelOfWindowCenter_WhenWindowSizeIsOdd()
        {
            var window = new DesktopRect(0, 0, 3, 5);
            var client = new DesktopRect(0, 0, 10, 10);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 10, 10);

            AssertPoint(point, 1.5, 7.5);
        }

        // 左のモニター・上のモニター・右下のモニター・アバターのウィンドウの中
        [TestCase(-1920, -300, -1000, 500, -1560, 550)]
        [TestCase(200, -1080, 600, -880, 300, 1630)]
        [TestCase(2000, 1200, 2400, 1600, 2100, -750)]
        [TestCase(150, 100, 250, 200, 100, 500)]
        public void Resolve_ReturnsWindowCenterAsIs_WhetherItLiesOutsideOrInsideAvatarWindow(
            int left, int top, int right, int bottom, double expectedX, double expectedY)
        {
            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, new DesktopRect(left, top, right, bottom), Client, ClientWidth, ClientHeight);

            AssertPoint(point, expectedX, expectedY);
        }

        [Test]
        public void Resolve_ReturnsPointRelativeToAvatarWindow_WhenAvatarWindowIsOnNegativeMonitor()
        {
            var client = new DesktopRect(-2000, -1200, -1200, -600);
            var window = new DesktopRect(-1800, -1000, -1400, -800);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 800, 600);

            // 中心は (-1600, -900)。描画領域の左（-2000）から 400、下（-600）から 300 上
            AssertPoint(point, 400, 300);
        }

        [Test]
        public void Resolve_ComputesCenterWithoutOverflow_WhenWindowSpansWholeIntRange()
        {
            var window = new DesktopRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);
            var client = new DesktopRect(0, 0, 10, 10);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 10, 10);

            AssertPoint(point, -0.5, 10.5);
        }

        [Test]
        public void Resolve_ComputesPointWithoutOverflow_WhenWindowAndAvatarWindowAreAtOppositeIntEnds()
        {
            var window = new DesktopRect(int.MaxValue - 2, int.MaxValue - 2, int.MaxValue, int.MaxValue);
            var client = new DesktopRect(int.MinValue, int.MinValue, int.MinValue + 10, int.MinValue + 10);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 10, 10);

            // 中心は (2147483646, 2147483646)
            AssertPoint(point, 2147483646.0 + 2147483648.0, (-2147483648.0 + 10) - 2147483646.0);
        }

        [Test]
        public void Resolve_ReturnsCursor_WhenTargetIsWindowButThereIsNoWindow()
        {
            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, null, Client, ClientWidth, ClientHeight);

            AssertPoint(point, Cursor.X, Cursor.Y);
        }

        [Test]
        public void Resolve_ReturnsCursor_WhenTargetIsWindowButAvatarWindowPositionIsUnusable()
        {
            foreach (var window in new DesktopRect?[] { null, Window })
            {
                var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, null, ClientWidth, ClientHeight);

                AssertPoint(point, Cursor.X, Cursor.Y, "window=" + window.HasValue);
            }
        }

        // ---- 描画領域の px と Unity の画面の px の比 ----

        private static void AssertScaledPoint(ScreenPoint actual, double x, double y, string because = null)
        {
            Assert.That(actual.X, Is.EqualTo(x).Within(System.Math.Abs(x) * RelativeTolerance), because + " x");
            Assert.That(actual.Y, Is.EqualTo(y).Within(System.Math.Abs(y) * RelativeTolerance), because + " y");
        }

        // 描画領域 800x600 の中で、中心は左から 400.5、下から 350。期待値は (400.5 * 画面の幅 / 800, 350 * 画面の高さ / 600)
        [TestCase(1000, 750, 500.625, 437.5)]
        [TestCase(600, 450, 300.375, 262.5)]
        [TestCase(1200, 400, 600.75, 233.33333333333334)]
        [TestCase(533, 601, 266.833125, 350.58333333333331)]
        public void Resolve_ScalesWindowCenterByScreenToClientRatio_WhenScreenSizeDiffersFromClientSize(
            double screenWidth, double screenHeight, double expectedX, double expectedY)
        {
            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, Window, Client, screenWidth, screenHeight);

            AssertScaledPoint(point, expectedX, expectedY);
        }

        [Test]
        public void Resolve_KeepsFractionOfScaledPoint_WhenRatioDoesNotDivideEvenly()
        {
            // 描画領域 3x7 の中で、中心 (0.5, 0.5) は左から 0.5、下から 6.5
            var window = new DesktopRect(0, 0, 1, 1);
            var client = new DesktopRect(0, 0, 3, 7);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 10, 10);

            AssertScaledPoint(point, 5.0 / 3.0, 65.0 / 7.0);
        }

        // 左のモニター・上のモニター・右下のモニター（描画領域 800x600 の外）
        [TestCase(-1920, -300, -1000, 500, 1000, 750, -1950, 687.5)]
        [TestCase(200, -1080, 600, -880, 600, 450, 225, 1222.5)]
        [TestCase(2000, 1200, 2400, 1600, 1200, 400, 3150, -500)]
        public void Resolve_ScalesPointOutsideAvatarWindowBySameRatio_WhenWindowIsOnAnotherMonitor(
            int left, int top, int right, int bottom, double screenWidth, double screenHeight, double expectedX, double expectedY)
        {
            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, new DesktopRect(left, top, right, bottom), Client, screenWidth, screenHeight);

            AssertScaledPoint(point, expectedX, expectedY);
        }

        [Test]
        public void Resolve_ScalesPointBySameRatio_WhenAvatarWindowIsOnNegativeMonitor()
        {
            // 描画領域 800x600 の中で、中心は左から 400、下から 300
            var client = new DesktopRect(-2000, -1200, -1200, -600);
            var window = new DesktopRect(-1800, -1000, -1400, -800);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 1200, 400);

            AssertScaledPoint(point, 600, 200);
        }

        [Test]
        public void Resolve_ReturnsCursor_WhenAvatarClientWidthOrHeightIsNotPositive()
        {
            var clients = new[]
            {
                ("幅が 0", new DesktopRect(100, 50, 100, 650)),
                ("高さが 0", new DesktopRect(100, 50, 900, 50)),
                ("右 < 左", new DesktopRect(900, 50, 100, 650)),
                ("下 < 上", new DesktopRect(100, 650, 900, 50)),
                ("右が int の最小・左が最大", new DesktopRect(int.MaxValue, 0, int.MinValue, 10)),
                ("下が int の最小・上が最大", new DesktopRect(0, int.MaxValue, 10, int.MinValue)),
            };

            foreach (var (because, client) in clients)
            {
                var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, Window, client, ClientWidth, ClientHeight);

                AssertPoint(point, Cursor.X, Cursor.Y, because);
            }
        }

        [Test]
        public void Resolve_ReturnsCursor_WhenScreenSizeIsNotPositiveFinite()
        {
            var bad = new[] { 0.0, -0.0, -800.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity };

            foreach (var value in bad)
            {
                AssertPoint(LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, Window, Client, value, ClientHeight), Cursor.X, Cursor.Y, "幅=" + value);
                AssertPoint(LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, Window, Client, ClientWidth, value), Cursor.X, Cursor.Y, "高さ=" + value);
            }
        }

        [Test]
        public void Resolve_ReturnsFiniteScaledPoint_WhenWindowSpansWholeIntRange()
        {
            var window = new DesktopRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);
            var client = new DesktopRect(0, 0, 10, 10);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 20, 5);

            // 中心は (-0.5, -0.5)。左から -0.5、下から 10.5
            AssertScaledPoint(point, -1, 5.25);
        }

        [Test]
        public void Resolve_ReturnsFiniteScaledPoint_WhenWindowAndAvatarWindowAreAtOppositeIntEnds()
        {
            var window = new DesktopRect(int.MaxValue - 2, int.MaxValue - 2, int.MaxValue, int.MaxValue);
            var client = new DesktopRect(int.MinValue, int.MinValue, int.MinValue + 10, int.MinValue + 10);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 30, 5);

            // 左から 4294967294、下から -4294967284
            AssertScaledPoint(point, 4294967294.0 * 3, -4294967284.0 / 2);
        }

        [Test]
        public void Resolve_UsesClientSizeWithoutOverflow_WhenAvatarClientSpansWholeIntRange()
        {
            // 幅と高さは 4294967295。int の差では -1 になり、正でないと見誤る
            var client = new DesktopRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);
            var window = new DesktopRect(0, 0, 2, 2);

            var point = LookPoint.Resolve(LookTargetKind.Window, Cursor, Head, window, client, 4294967295.0 / 2, 4294967295.0);

            // 中心 (1, 1) は左から 2147483649、下から 2147483646
            AssertScaledPoint(point, 2147483649.0 / 2, 2147483646.0);
        }

        // ---- ウィンドウの選び方 ----

        [Test]
        public void TryPickWindow_PicksFirstCandidateThatMeetsEveryCondition()
        {
            var first = new DesktopRect(10, 20, 310, 120);
            var second = new DesktopRect(50, 60, 350, 160);
            var list = Unfit.Select(u => u.candidate).Concat(new[] { Candidate(first), Candidate(second) }).ToList();

            AssertRect(Pick(list), first);
        }

        [Test]
        public void TryPickWindow_PicksFrontmostCandidate_WhenEveryCandidateMeetsTheConditions()
        {
            var front = new DesktopRect(-300, -200, -100, -50);
            var list = new[] { Candidate(front), Candidate(Window), Candidate(new DesktopRect(0, 0, 400, 300)) };

            AssertRect(Pick(list), front);
        }

        [Test]
        public void TryPickWindow_SkipsCandidate_WhenItFailsAnyOneCondition()
        {
            foreach (var (because, candidate) in Unfit)
            {
                AssertRect(Pick(new[] { candidate, Candidate(Behind) }, because), Behind, because);
                AssertNone(new[] { candidate }, because);
            }
        }

        [Test]
        public void TryPickWindow_ReturnsNone_WhenOnlyShellWindowIsLeftBehindMinimizedWindows()
        {
            // すべてのウィンドウを最小化した状態: 最小化された候補が手前に並び、いちばん奥にデスクトップ（題・最上位・見えている）が残る
            var desktop = Candidate(new DesktopRect(0, 0, 1920, 1080), isShell: true);
            var list = Enumerable.Range(0, 5)
                .Select(i => Candidate(Sized(10 * i), isMinimized: true))
                .Concat(new[] { desktop })
                .ToList();

            AssertNone(list);
        }

        // 幅の下限 200・高さの下限 60 の内外。片方だけ満たすものを含む
        [TestCase(200, 60, true)]
        [TestCase(201, 61, true)]
        [TestCase(199, 60, false)]
        [TestCase(200, 59, false)]
        [TestCase(199, 59, false)]
        [TestCase(199, 1000, false)]
        [TestCase(1000, 59, false)]
        [TestCase(1, 1, false)]
        public void TryPickWindow_PicksCandidateOnlyWhenWidthIsAtLeast200AndHeightIsAtLeast60(int width, int height, bool picked)
        {
            Assert.That(LookPoint.MinWindowWidth, Is.EqualTo(200));
            Assert.That(LookPoint.MinWindowHeight, Is.EqualTo(60));
            var rect = new DesktopRect(-50, -30, -50 + width, -30 + height);

            var chosen = Pick(new[] { Candidate(rect), Candidate(Behind) });

            AssertRect(chosen, picked ? rect : Behind, width + "x" + height);
        }

        [Test]
        public void TryPickWindow_ReturnsNone_WhenNoCandidateMeetsTheConditions()
        {
            AssertNone(Unfit.Select(u => u.candidate).ToList());
            AssertNone(NotPositiveRects.Select(r => Candidate(r.rect)).ToList());
        }

        [Test]
        public void TryPickWindow_ReturnsNone_WhenListIsEmpty()
        {
            AssertNone(new WindowCandidate[0]);
        }

        [Test]
        public void TryPickWindow_SkipsCandidate_WhenWidthOrHeightIsNotPositive()
        {
            foreach (var (because, rect) in NotPositiveRects)
            {
                AssertRect(Pick(new[] { Candidate(rect), Candidate(Behind) }, because), Behind, because);
            }
        }

        [Test]
        public void TryPickWindow_PicksWindow_WhenItSpansWholeIntRange()
        {
            var whole = new DesktopRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);

            AssertRect(Pick(new[] { Candidate(whole), Candidate(Window) }), whole);
        }

        [Test]
        public void TryPickWindow_PicksWindow_WhenItLiesOnNegativeCoordinates()
        {
            var negative = new DesktopRect(-3840, -2160, -1920, -1080);

            AssertRect(Pick(new[] { Candidate(negative) }), negative);
        }

        [Test]
        public void TryPickWindow_PicksCandidateAtPosition256_WhenEveryCandidateInFrontIsUnfit()
        {
            Assert.That(LookPoint.MaxWindowCandidates, Is.EqualTo(256));
            var last = new DesktopRect(7, 8, 307, 108);
            foreach (var (because, unfit) in Unfit)
            {
                var list = Enumerable.Repeat(unfit, 255).Concat(new[] { Candidate(last) }).ToList();

                AssertRect(Pick(list, because), last, because);
            }
        }

        [Test]
        public void TryPickWindow_ReturnsNone_WhenOnlyCandidatesPast256MeetTheConditions()
        {
            var unfits = Unfit.Select(u => u.candidate).Concat(new[] { Candidate(new DesktopRect(0, 0, 199, 59)) }).ToArray();
            foreach (var count in new[] { 256, 257, 10000 })
            {
                // 条件を外す理由を順に変えながら並べる
                var list = Enumerable.Range(0, count).Select(i => unfits[i % unfits.Length])
                    .Concat(new[] { Candidate(Window), Candidate(Window) })
                    .ToList();

                AssertNone(list, "前に " + count + " 個");
            }
        }

        // ---- 入口に何を書くか ----

        // 1 秒の直前と直後（double で表せるいちばん近い値）
        private const double JustBeforeOneSecond = 0.9999999999999999;
        private const double JustAfterOneSecond = 1.0000000000000002;

        // 最後に点を書いてから 1 秒未満（頭の点へ寄せている途中）
        private static readonly double?[] Releasing = { 0.0, 1.0 / 60, 0.5, JustBeforeOneSecond };

        // 寄せ終わった・一度も書いていない・使えない秒数
        private static readonly double?[] Released =
        {
            null,
            1.0,
            JustAfterOneSecond,
            2.5,
            1e9,
            double.MaxValue,
            -double.Epsilon,
            -1.0 / 60,
            -1.0,
            double.NaN,
            double.PositiveInfinity,
            double.NegativeInfinity,
        };

        private static IEnumerable<double?> AllSeconds
        {
            get { return Releasing.Concat(Released); }
        }

        private static string Label(bool hasPoint, bool hasHead, bool trackingEnabled, double? seconds)
        {
            return "hasPoint=" + hasPoint + " hasHead=" + hasHead + " trackingEnabled=" + trackingEnabled
                + " seconds=" + (seconds.HasValue ? seconds.Value.ToString("R") : "null");
        }

        [Test]
        public void Decide_ReleasesForOneSecond_AndBoundaryValuesLieJustBeforeAndAfterIt()
        {
            Assert.That(LookPoint.ReleaseSeconds, Is.EqualTo(1.0));
            Assert.That(JustBeforeOneSecond, Is.LessThan(1.0));
            Assert.That(JustAfterOneSecond, Is.GreaterThan(1.0));
        }

        [Test]
        public void Decide_ReturnsPoint_WhenPointIsKnownWhateverTheSettingAndSeconds()
        {
            foreach (var hasHead in new[] { false, true })
            {
                foreach (var enabled in new[] { false, true })
                {
                    foreach (var seconds in AllSeconds)
                    {
                        Assert.That(LookPoint.Decide(true, hasHead, enabled, seconds), Is.EqualTo(LookWrite.Point), Label(true, hasHead, enabled, seconds));
                    }
                }
            }
        }

        [Test]
        public void Decide_ReturnsNone_WhenMouseTrackingIsOnAndThereIsNoPointWhateverTheSeconds()
        {
            foreach (var hasHead in new[] { false, true })
            {
                foreach (var seconds in AllSeconds)
                {
                    Assert.That(LookPoint.Decide(false, hasHead, true, seconds), Is.EqualTo(LookWrite.None), Label(false, hasHead, true, seconds));
                }
            }
        }

        [Test]
        public void Decide_ReturnsHead_WhenMouseTrackingIsOffAndPointWasWrittenLessThanOneSecondAgo()
        {
            foreach (var seconds in Releasing)
            {
                Assert.That(LookPoint.Decide(false, true, false, seconds), Is.EqualTo(LookWrite.Head), Label(false, true, false, seconds));
            }
        }

        [TestCase(1.0)]
        [TestCase(JustAfterOneSecond)]
        [TestCase(2.5)]
        [TestCase(1e9)]
        [TestCase(double.MaxValue)]
        public void Decide_ReturnsNone_WhenMouseTrackingIsOffAndPointWasWrittenOneSecondOrMoreAgo(double seconds)
        {
            Assert.That(LookPoint.Decide(false, true, false, seconds), Is.EqualTo(LookWrite.None));
        }

        [Test]
        public void Decide_ReturnsNone_WhenMouseTrackingIsOffAndPointWasNeverWritten()
        {
            foreach (var hasHead in new[] { false, true })
            {
                Assert.That(LookPoint.Decide(false, hasHead, false, null), Is.EqualTo(LookWrite.None), "hasHead=" + hasHead);
            }
        }

        [Test]
        public void Decide_ReturnsNone_WhenMouseTrackingTurnsOnWhileReleasing()
        {
            foreach (var seconds in Releasing)
            {
                Assert.That(LookPoint.Decide(false, true, false, seconds), Is.EqualTo(LookWrite.Head), "オフ " + Label(false, true, false, seconds));
                Assert.That(LookPoint.Decide(false, true, true, seconds), Is.EqualTo(LookWrite.None), "オンに変わった " + Label(false, true, true, seconds));
            }
        }

        [Test]
        public void Decide_ReturnsPoint_WhenPointIsKnownAgainWhileReleasing()
        {
            foreach (var seconds in Releasing)
            {
                Assert.That(LookPoint.Decide(true, true, false, seconds), Is.EqualTo(LookWrite.Point), Label(true, true, false, seconds));
            }
        }

        [Test]
        public void Decide_ReturnsNone_WhenHeadPointIsUnknownWhileReleasing()
        {
            foreach (var seconds in Releasing)
            {
                Assert.That(LookPoint.Decide(false, false, false, seconds), Is.EqualTo(LookWrite.None), Label(false, false, false, seconds));
            }
        }

        [TestCase(-double.Epsilon)]
        [TestCase(-1.0 / 60)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Decide_ReturnsNone_WhenSecondsAreNegativeOrNotFinite(double seconds)
        {
            Assert.That(LookPoint.Decide(false, true, false, seconds), Is.EqualTo(LookWrite.None));
        }

        [Test]
        public void Decide_FollowsTheRulesInOrder_ForEveryCombinationOfInputs()
        {
            // 規則: 点があれば Point。なければ、オンなら None。オフなら、1 秒未満で頭の点があるときだけ Head、それ以外は None
            var cases = 0;
            foreach (var hasPoint in new[] { false, true })
            {
                foreach (var hasHead in new[] { false, true })
                {
                    foreach (var enabled in new[] { false, true })
                    {
                        foreach (var seconds in AllSeconds)
                        {
                            var releasing = Releasing.Contains(seconds);
                            var expected = hasPoint ? LookWrite.Point : enabled ? LookWrite.None : releasing && hasHead ? LookWrite.Head : LookWrite.None;

                            Assert.That(LookPoint.Decide(hasPoint, hasHead, enabled, seconds), Is.EqualTo(expected), Label(hasPoint, hasHead, enabled, seconds));
                            cases++;
                        }
                    }
                }
            }

            Assert.That(cases, Is.EqualTo(2 * 2 * 2 * (Releasing.Length + Released.Length)));
        }
    }
}
