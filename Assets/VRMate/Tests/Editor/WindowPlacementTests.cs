using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 起動時に復元するウィンドウ位置の決定。中心 = (x + width/2, y + height/2) がいずれかの有効なモニターの閉区間上にあれば位置をそのまま返し、
    /// なければ中心から最も近いモニター（同じ距離なら番号が小さい方）へ、中心がその閉区間に入るよう最小限だけ平行移動する。
    /// ウィンドウ全体をモニターに収めることはしない。
    /// </summary>
    public class WindowPlacementTests
    {
        // 奇数にして、幅・高さの半分が整数にならない（768.5, 512.5）ようにする
        private const float W = 1537f;
        private const float H = 1025f;

        private const float Tolerance = 1e-3f;

        private static readonly ScreenRect Primary = new ScreenRect(0f, 0f, 1920f, 1080f);

        private static ScreenRect R(float x, float y, float width, float height)
        {
            return new ScreenRect(x, y, width, height);
        }

        private static IReadOnlyList<ScreenRect> Monitors(params ScreenRect[] monitors)
        {
            return monitors;
        }

        private static int Bits(float value)
        {
            return BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        }

        private static string Describe(IReadOnlyList<ScreenRect> monitors)
        {
            if (monitors == null)
            {
                return "null";
            }

            var parts = new List<string>();
            for (var i = 0; i < monitors.Count; i++)
            {
                var m = monitors[i];
                parts.Add("#" + i + "(" + m.X + ", " + m.Y + ", " + m.Width + ", " + m.Height + ")");
            }

            return "[" + string.Join(" ", parts) + "]";
        }

        private static bool IsValid(ScreenRect m)
        {
            return IsFinite(m.X) && IsFinite(m.Y) && IsFinite(m.Width) && IsFinite(m.Height) && m.Width > 0f && m.Height > 0f;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>倍精度で中心を求め、モニターの閉区間上にあるか。</summary>
        private static bool CenterOn(ScreenRect m, double x, double y, double width, double height)
        {
            var cx = x + width / 2.0;
            var cy = y + height / 2.0;
            return m.X <= cx && cx <= (double)m.X + m.Width && m.Y <= cy && cy <= (double)m.Y + m.Height;
        }

        private static double DistanceToRect(ScreenRect m, double cx, double cy)
        {
            var dx = Math.Max(Math.Max((double)m.X - cx, 0.0), cx - ((double)m.X + m.Width));
            var dy = Math.Max(Math.Max((double)m.Y - cy, 0.0), cy - ((double)m.Y + m.Height));
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static void AssertKeeps(float x, float y, float width, float height, IReadOnlyList<ScreenRect> monitors, string because)
        {
            float rx;
            float ry;
            var restored = WindowPlacement.TryRestore(x, y, width, height, monitors, out rx, out ry);

            var where = because + "（位置 " + x + ", " + y + " / サイズ " + width + "x" + height + " / モニター " + Describe(monitors) + "）";
            Assert.That(restored, Is.True, where + ": 復元しなかった");
            Assert.That(Bits(rx), Is.EqualTo(Bits(x)), where + ": x が入力のままでない（実際 " + rx + "）");
            Assert.That(Bits(ry), Is.EqualTo(Bits(y)), where + ": y が入力のままでない（実際 " + ry + "）");
        }

        private static void AssertMoves(
            float x, float y, float width, float height, IReadOnlyList<ScreenRect> monitors,
            float expectedX, float expectedY, int expectedMonitor, string because)
        {
            float rx;
            float ry;
            var restored = WindowPlacement.TryRestore(x, y, width, height, monitors, out rx, out ry);

            var where = because + "（位置 " + x + ", " + y + " / サイズ " + width + "x" + height + " / モニター " + Describe(monitors) + "）";
            Assert.That(restored, Is.True, where + ": 復元しなかった");
            Assert.That(IsFinite(rx) && IsFinite(ry), Is.True, where + ": 位置が有限でない（実際 " + rx + ", " + ry + "）");
            Assert.That(rx, Is.EqualTo(expectedX).Within(Tolerance), where + ": x");
            Assert.That(ry, Is.EqualTo(expectedY).Within(Tolerance), where + ": y");
            Assert.That(
                CenterOn(monitors[expectedMonitor], rx, ry, width, height),
                Is.True,
                where + ": 返した位置 " + rx + ", " + ry + " の中心がモニター #" + expectedMonitor + " の上にない");
        }

        private static void AssertDeclines(float x, float y, float width, float height, IReadOnlyList<ScreenRect> monitors, string because)
        {
            float rx;
            float ry;
            var restored = WindowPlacement.TryRestore(x, y, width, height, monitors, out rx, out ry);

            Assert.That(
                restored,
                Is.False,
                because + "（位置 " + x + ", " + y + " / サイズ " + width + "x" + height + " / モニター " + Describe(monitors) + "）: 復元した（" + rx + ", " + ry + "）");
        }

        // ---- ScreenRect ----

        [Test]
        public void ScreenRect_KeepsEachValue()
        {
            var rect = new ScreenRect(-1920.5f, -200f, 1537f, 1025f);

            Assert.That(rect.X, Is.EqualTo(-1920.5f));
            Assert.That(rect.Y, Is.EqualTo(-200f));
            Assert.That(rect.Width, Is.EqualTo(1537f));
            Assert.That(rect.Height, Is.EqualTo(1025f));
        }

        // ---- 中心がモニター上にある ----

        [Test]
        public void TryRestore_KeepsPosition_WhenCenterIsInsideMonitor()
        {
            AssertKeeps(100f, 50f, W, H, Monitors(Primary), "中心 868.5, 562.5");
            AssertKeeps(0f, 0f, W, H, Monitors(Primary), "左上が原点");
            AssertKeeps(-700f, -500f, W, H, Monitors(Primary), "ウィンドウの左上がモニターの外にはみ出す");
            AssertKeeps(1100f, 500f, W, H, Monitors(Primary), "ウィンドウの右下がモニターの外にはみ出す");
        }

        [Test]
        public void TryRestore_KeepsPosition_WhenCenterIsOnMonitorEdge()
        {
            // 中心の x が 0 / 1920、y が 0 / 1080 ちょうど
            var xs = new[] { -768.5f, 1151.5f, 100f };
            var ys = new[] { -512.5f, 567.5f, 50f };

            foreach (var x in xs)
            {
                foreach (var y in ys)
                {
                    AssertKeeps(x, y, W, H, Monitors(Primary), "境界ちょうど");
                }
            }
        }

        [Test]
        public void TryRestore_ReturnsInputBits_WhenCenterIsOnMonitor()
        {
            // (x + 768.5) - 768.5 が x と同じビットにならない値を含める
            var negativeZero = BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)0x80000000)), 0);

            AssertKeeps(negativeZero, negativeZero, W, H, Monitors(Primary), "-0");
            AssertKeeps(100.3f, 0.1f, W, H, Monitors(Primary), "小数");
            AssertKeeps(-768.4999f, 567.4999f, W, H, Monitors(Primary), "境界のわずかに内側");
            AssertKeeps(1e-30f, -1e-30f, W, H, Monitors(Primary), "0 に近い値");

            // 片方の軸は境界ちょうど、もう片方は小数
            AssertKeeps(100.3f, -512.5f, W, H, Monitors(Primary), "上の境界ちょうど");
            AssertKeeps(100.3f, 567.5f, W, H, Monitors(Primary), "下の境界ちょうど");
            AssertKeeps(-768.5f, 0.1f, W, H, Monitors(Primary), "左の境界ちょうど");
            AssertKeeps(1151.5f, 0.1f, W, H, Monitors(Primary), "右の境界ちょうど");
        }

        [Test]
        public void TryRestore_KeepsPosition_WhenCenterIsOnNonPrimaryMonitor()
        {
            var left = R(-1920f, -200f, 1920f, 1080f);
            var above = R(0f, -1440f, 2560f, 1440f);

            AssertKeeps(-1500f, 0f, W, H, Monitors(Primary, left), "左にある負の座標のモニター");
            AssertKeeps(-1500f, 0f, W, H, Monitors(left, Primary), "左にある負の座標のモニターが先頭");
            AssertKeeps(500f, -1200f, W, H, Monitors(Primary, left, above), "上にあるモニター");
            AssertKeeps(1151.5f, 100f, W, H, Monitors(Primary, R(1920f, 0f, 1920f, 1080f)), "隣り合うモニターの境目");
            AssertKeeps(1300f, 100f, W, H, Monitors(Primary, R(1920f, 0f, 1920f, 1080f)), "隣の右のモニター");
            AssertKeeps(-768.5f, -512.5f, W, H, Monitors(left, above), "2 枚の角が接する点");
        }

        [Test]
        public void TryRestore_KeepsPosition_WhenCenterIsOnOverlappingOrNestedMonitors()
        {
            var overlapping = R(1000f, 500f, 1920f, 1080f);
            var nested = R(200f, 100f, 800f, 600f);

            AssertKeeps(500f, 200f, W, H, Monitors(Primary, overlapping), "重なった部分");
            AssertKeeps(1800f, 800f, W, H, Monitors(Primary, overlapping), "重なったモニターの片方だけ");
            AssertKeeps(-200f, -100f, W, H, Monitors(Primary, nested), "入れ子の内側");
            AssertKeeps(-200f, -100f, W, H, Monitors(nested, Primary), "入れ子の内側が先頭");
        }

        [Test]
        public void TryRestore_KeepsPosition_WhenWindowIsLargerThanMonitor()
        {
            AssertKeeps(-1000f, -900f, 4001f, 3001f, Monitors(Primary), "中心 1000.5, 600.5");
            AssertKeeps(-2000.5f, -1500.5f, 4001f, 3001f, Monitors(Primary), "中心が左上の角ちょうど");
        }

        // ---- 中心がどのモニターの上にもない ----

        [Test]
        public void TryRestore_MovesCenterOntoEdge_WhenCenterIsJustOutside()
        {
            AssertMoves(1152f, 50f, W, H, Monitors(Primary), 1151.5f, 50f, 0, "右に 0.5 外");
            AssertMoves(-769f, 50f, W, H, Monitors(Primary), -768.5f, 50f, 0, "左に 0.5 外");
            AssertMoves(100f, -513f, W, H, Monitors(Primary), 100f, -512.5f, 0, "上に 0.5 外");
            AssertMoves(100f, 568f, W, H, Monitors(Primary), 100f, 567.5f, 0, "下に 0.5 外");
            AssertMoves(1152f, 568f, W, H, Monitors(Primary), 1151.5f, 567.5f, 0, "右下に 0.5 外");
        }

        [Test]
        public void TryRestore_ClampsEachAxisIndependently_WhenCenterIsOutsideInAnyDirection()
        {
            AssertMoves(5000f, 50f, W, H, Monitors(Primary), 1151.5f, 50f, 0, "右");
            AssertMoves(-5000f, 50f, W, H, Monitors(Primary), -768.5f, 50f, 0, "左");
            AssertMoves(100f, -4000f, W, H, Monitors(Primary), 100f, -512.5f, 0, "上");
            AssertMoves(100f, 3000f, W, H, Monitors(Primary), 100f, 567.5f, 0, "下");
            AssertMoves(5000f, 3000f, W, H, Monitors(Primary), 1151.5f, 567.5f, 0, "右下");
            AssertMoves(-5000f, -4000f, W, H, Monitors(Primary), -768.5f, -512.5f, 0, "左上");
            AssertMoves(5000f, -4000f, W, H, Monitors(Primary), 1151.5f, -512.5f, 0, "右上");
            AssertMoves(-5000f, 3000f, W, H, Monitors(Primary), -768.5f, 567.5f, 0, "左下");
        }

        [Test]
        public void TryRestore_MovesCenterOntoMonitor_WhenPositionIsHuge()
        {
            AssertMoves(1e7f, 50f, W, H, Monitors(Primary), 1151.5f, 50f, 0, "x = 1e7");
            AssertMoves(-1e7f, -1e7f, W, H, Monitors(Primary), -768.5f, -512.5f, 0, "x = y = -1e7");
            AssertMoves(100f, 1e7f, W, H, Monitors(Primary), 100f, 567.5f, 0, "y = 1e7");
            AssertMoves(float.MaxValue, float.MaxValue, W, H, Monitors(Primary), 1151.5f, 567.5f, 0, "float.MaxValue");
            AssertMoves(-float.MaxValue, -float.MaxValue, W, H, Monitors(Primary), -768.5f, -512.5f, 0, "-float.MaxValue");
        }

        [Test]
        public void TryRestore_MovesCenterOntoNegativeCoordinateMonitor()
        {
            var negative = R(-1920f, -1080f, 1920f, 1080f);

            AssertMoves(-5000f, -200f, W, H, Monitors(negative), -2688.5f, -512.5f, 0, "左に外れた");
            AssertMoves(-1500f, -3000f, W, H, Monitors(negative), -1500f, -1592.5f, 0, "上に外れた");
        }

        [Test]
        public void TryRestore_DoesNotFitWholeWindowIntoMonitor()
        {
            AssertMoves(3000f, 0f, 4001f, 3001f, Monitors(Primary), -80.5f, -420.5f, 0, "モニターより大きいウィンドウ");
            AssertMoves(2000f, 50f, W, H, Monitors(Primary), 1151.5f, 50f, 0, "右半分ははみ出したまま");
        }

        /// <summary>
        /// 幅・高さが小数のとき、「端 - 半分」を float に丸めると中心が端のわずかに外へ出ることがある。
        /// 返した位置の中心は、それでも倍精度でモニターの閉区間上にある。
        /// 正の位置・負の位置のそれぞれで、内側が大きい向きと小さい向きの両方を含める。
        /// </summary>
        [Test]
        public void TryRestore_KeepsCenterOnMonitor_WhenFloatRoundingWouldPushItPastEdge()
        {
            var negative = R(-1920f, -1080f, 1920f, 1080f);
            var farLeft = R(-3920f, -1080f, 1920f, 1080f);
            var right = R(3000f, 0f, 1920f, 1080f);

            AssertMoves(5000f, 10f, 1000.7f, 1024f, Monitors(Primary), 1419.65f, 10f, 0, "右端、正の位置");
            AssertMoves(0f, 10f, 1000.1f, 1024f, Monitors(right), 2499.95f, 10f, 0, "左端、正の位置");
            AssertMoves(-9000f, -600f, 1000.1f, 1024f, Monitors(negative), -2420.05f, -600f, 0, "左端、負の位置");
            AssertMoves(0f, -600f, 1000.3f, 1024f, Monitors(farLeft), -2500.15f, -600f, 0, "右端、負の位置");
            AssertMoves(10f, 5000f, 1024f, 1000.2f, Monitors(Primary), 10f, 579.9f, 0, "下端、正の位置");
            AssertMoves(-1500f, -9000f, 1024f, 1000.1f, Monitors(negative), -1500f, -1580.05f, 0, "上端、負の位置");
            AssertMoves(5000f, 5000f, 1000.7f, 1000.2f, Monitors(Primary), 1419.65f, 579.9f, 0, "右下の角");
        }

        [Test]
        public void TryRestore_MovesToNearestMonitor_WhenCenterIsBetweenMonitors()
        {
            var right = R(3000f, 0f, 1920f, 1080f);

            // 中心 x 2600: 左のモニターまで 680、右のモニターまで 400
            AssertMoves(1831.5f, 50f, W, H, Monitors(Primary, right), 2231.5f, 50f, 1, "右の方が近い");
            AssertMoves(1831.5f, 50f, W, H, Monitors(right, Primary), 2231.5f, 50f, 0, "右の方が近い（右が先頭）");

            // 中心 x 2200: 左まで 280、右まで 800
            AssertMoves(1431.5f, 50f, W, H, Monitors(right, Primary), 1151.5f, 50f, 1, "左の方が近い");
        }

        [Test]
        public void TryRestore_MeasuresEuclideanDistanceToRectangle()
        {
            // 中心はどれも 0, 0
            var x = -768.5f;
            var y = -512.5f;

            // diagonal: dx 300, dy 400 → 500（マンハッタン 700、チェビシェフ 400）
            var diagonal = R(300f, 400f, 1000f, 1000f);
            // straight600: dy 600 → 600（マンハッタン 600）
            var straight600 = R(-500f, -1600f, 1000f, 1000f);
            // straight450: dy 450 → 450（チェビシェフ 450）
            var straight450 = R(-500f, 450f, 1000f, 1000f);

            AssertMoves(x, y, W, H, Monitors(straight600, diagonal), -468.5f, -112.5f, 1, "マンハッタン距離なら番号 0 になる");
            AssertMoves(x, y, W, H, Monitors(diagonal, straight450), -768.5f, -62.5f, 1, "チェビシェフ距離なら番号 0 になる");

            // big: 矩形までは 500、矩形の中心（2500, 0）までは 2500
            // small: 矩形までは 700、矩形の中心（-1200, 0）までは 1200
            var big = R(500f, -3000f, 4000f, 6000f);
            var small = R(-1700f, -100f, 1000f, 200f);

            AssertMoves(x, y, W, H, Monitors(small, big), -268.5f, -512.5f, 1, "モニターの中心までの距離なら番号 0 になる");
        }

        [Test]
        public void TryRestore_PrefersLowerIndex_WhenDistancesTie()
        {
            var x = -768.5f;
            var y = -512.5f;

            // どちらも中心から 100
            var right = R(100f, -500f, 1000f, 1000f);
            var left = R(-1100f, -500f, 1000f, 1000f);

            AssertMoves(x, y, W, H, Monitors(right, left), -668.5f, -512.5f, 0, "右が番号 0");
            AssertMoves(x, y, W, H, Monitors(left, right), -868.5f, -512.5f, 0, "左が番号 0");

            // 斜めの 500（dx 300, dy 400）と真横の 500
            var diagonal = R(300f, 400f, 1000f, 1000f);
            var side = R(-1500f, -500f, 1000f, 1000f);

            AssertMoves(x, y, W, H, Monitors(diagonal, side), -468.5f, -112.5f, 0, "斜めが番号 0");
            AssertMoves(x, y, W, H, Monitors(side, diagonal), -1268.5f, -512.5f, 0, "真横が番号 0");

            // 番号の大きい方が後ろに複数ある
            AssertMoves(x, y, W, H, Monitors(R(5000f, 5000f, 10f, 10f), left, right, left), -868.5f, -512.5f, 1, "同じ距離が 3 枚");
        }

        [Test]
        public void TryRestore_ChoosesNearestOfEightMonitors()
        {
            // 1920x1080 を 4 列 2 行、100 の隙間を空けて並べる（番号は行優先）
            var monitors = new ScreenRect[8];
            for (var row = 0; row < 2; row++)
            {
                for (var col = 0; col < 4; col++)
                {
                    monitors[row * 4 + col] = R(col * 2020f, row * 1180f, 1920f, 1080f);
                }
            }

            // 中心 3960, 1130: 列 1 まで 20、列 2 まで 80、行 0 と行 1 まで 50 ずつ → 番号 1 と 5 が同じ距離
            AssertMoves(3191.5f, 617.5f, W, H, monitors, 3171.5f, 567.5f, 1, "隙間の交点の近く");

            // 中心 8000, 2300: 番号 7 の右下の外
            AssertMoves(7231.5f, 1787.5f, W, H, monitors, 7211.5f, 1747.5f, 7, "全体の右下の外");

            // 中心 3990, 500: 列 1 と列 2 の隙間のちょうど真ん中 → 番号 1
            AssertMoves(3221.5f, -12.5f, W, H, monitors, 3171.5f, -12.5f, 1, "隙間の真ん中");

            // 中心が番号 6 の上
            AssertKeeps(4100f, 1300f, W, H, monitors, "番号 6 の上");
        }

        // ---- 無効なモニター ----

        /// <summary>有効でないモニター。どれも、無効と扱わないと中心 900, 600 を含むか最も近くなる位置に置く。</summary>
        private static readonly ScreenRect[] InvalidMonitors =
        {
            R(900f, 0f, 0f, 1080f),
            R(0f, 600f, 1920f, 0f),
            R(0f, 0f, 0f, 0f),
            R(2000f, 0f, -1500f, 1080f),
            R(0f, 1200f, 1920f, -1000f),
            R(1920f, 1080f, -1920f, -1080f),
            R(float.NaN, 0f, 1920f, 1080f),
            R(0f, float.NaN, 1920f, 1080f),
            R(0f, 0f, float.NaN, 1080f),
            R(0f, 0f, 1920f, float.NaN),
            R(float.PositiveInfinity, 0f, 1920f, 1080f),
            R(float.NegativeInfinity, 0f, 1920f, 1080f),
            R(0f, float.NegativeInfinity, 1920f, 1080f),
            R(0f, float.PositiveInfinity, 1920f, 1080f),
            R(0f, 0f, float.PositiveInfinity, 1080f),
            R(0f, 0f, 1920f, float.PositiveInfinity),
            R(0f, 0f, float.NegativeInfinity, 1080f),
            R(float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity),
            R(800f, 500f, float.Epsilon * -1f, 200f),
        };

        [Test]
        public void TryRestore_IgnoresInvalidMonitor_WhenValidMonitorRemains()
        {
            // 中心 900, 600。有効なのは右の離れたモニターだけ
            var valid = R(3000f, 0f, 1920f, 1080f);

            foreach (var invalid in InvalidMonitors)
            {
                AssertMoves(131.5f, 87.5f, W, H, Monitors(invalid, valid), 2231.5f, 87.5f, 1, "無効が先頭");
                AssertMoves(131.5f, 87.5f, W, H, Monitors(valid, invalid), 2231.5f, 87.5f, 0, "無効が後ろ");
            }
        }

        [Test]
        public void TryRestore_PrefersLowerIndexAmongValidMonitors_WhenInvalidMonitorsComeFirst()
        {
            var right = R(100f, -500f, 1000f, 1000f);
            var left = R(-1100f, -500f, 1000f, 1000f);

            foreach (var invalid in InvalidMonitors)
            {
                AssertMoves(-768.5f, -512.5f, W, H, Monitors(invalid, invalid, left, invalid, right), -868.5f, -512.5f, 2, "同じ距離の有効なモニターの手前に無効");
            }
        }

        [Test]
        public void TryRestore_Declines_WhenNoValidMonitor()
        {
            foreach (var invalid in InvalidMonitors)
            {
                AssertDeclines(131.5f, 87.5f, W, H, Monitors(invalid), "無効なモニター 1 枚");
            }

            AssertDeclines(131.5f, 87.5f, W, H, InvalidMonitors, "無効なモニターだけ");
            AssertDeclines(131.5f, 87.5f, W, H, Monitors(), "0 枚");
            AssertDeclines(131.5f, 87.5f, W, H, null, "null");
        }

        // ---- 復元しない入力 ----

        [TestCase(float.NaN, 50f)]
        [TestCase(float.PositiveInfinity, 50f)]
        [TestCase(float.NegativeInfinity, 50f)]
        [TestCase(100f, float.NaN)]
        [TestCase(100f, float.PositiveInfinity)]
        [TestCase(100f, float.NegativeInfinity)]
        [TestCase(float.NaN, float.NaN)]
        [TestCase(float.PositiveInfinity, float.NegativeInfinity)]
        public void TryRestore_Declines_WhenPositionIsNotFinite(float x, float y)
        {
            AssertDeclines(x, y, W, H, Monitors(Primary), "位置が有限でない");
            AssertDeclines(x, y, W, H, Monitors(Primary, R(-1920f, 0f, 1920f, 1080f)), "位置が有限でない、2 枚");
        }

        [TestCase(0f, H)]
        [TestCase(-0f, H)]
        [TestCase(-1f, H)]
        [TestCase(-1537f, H)]
        [TestCase(float.NaN, H)]
        [TestCase(float.PositiveInfinity, H)]
        [TestCase(float.NegativeInfinity, H)]
        [TestCase(W, 0f)]
        [TestCase(W, -1f)]
        [TestCase(W, float.NaN)]
        [TestCase(W, float.PositiveInfinity)]
        [TestCase(W, float.NegativeInfinity)]
        [TestCase(0f, 0f)]
        public void TryRestore_Declines_WhenWindowSizeIsNotPositiveFinite(float width, float height)
        {
            AssertDeclines(100f, 50f, width, height, Monitors(Primary), "中心がモニター上にある位置");
            AssertDeclines(5000f, 3000f, width, height, Monitors(Primary), "中心がモニター外にある位置");
        }

        [Test]
        public void TryRestore_Declines_WhenNegativeZeroWidth()
        {
            var negativeZero = BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)0x80000000)), 0);

            AssertDeclines(100f, 50f, negativeZero, H, Monitors(Primary), "幅 -0");
            AssertDeclines(100f, 50f, W, negativeZero, Monitors(Primary), "高さ -0");
        }

        // ---- 不変条件 ----

        /// <summary>
        /// 構成と位置を総当たりして、返した位置での中心が有効なモニター上にあること、
        /// 保存位置の中心がすでにモニター上ならビットまで変えないこと、
        /// 動かした場合は移動量が中心から最も近い有効なモニターまでの距離に等しいことを確かめる。
        /// </summary>
        [Test]
        public void TryRestore_PutsCenterOnValidMonitorWithMinimalMove_ForManyLayouts()
        {
            var layouts = new[]
            {
                Monitors(Primary),
                Monitors(Primary, R(-1920f, -200f, 1920f, 1080f)),
                Monitors(R(-2560f, -1440f, 2560f, 1440f), Primary, R(1920f, 300f, 1080f, 1920f)),
                Monitors(Primary, R(1000f, 500f, 1920f, 1080f), R(200f, 100f, 800f, 600f)),
                Monitors(R(0f, 0f, 0f, 1080f), R(5000f, -3000f, 1280f, 720f), R(float.NaN, 0f, 10f, 10f), Primary),
                Monitors(
                    R(0f, 0f, 1920f, 1080f), R(2020f, 0f, 1920f, 1080f), R(4040f, 0f, 1920f, 1080f), R(6060f, 0f, 1920f, 1080f),
                    R(0f, 1180f, 1920f, 1080f), R(2020f, 1180f, 1920f, 1080f), R(4040f, 1180f, 1920f, 1080f), R(6060f, 1180f, 1920f, 1080f)),
            };
            var sizes = new[]
            {
                new[] { W, H }, new[] { 768f, 512f }, new[] { 4001f, 3001f }, new[] { 1f, 1f },
                new[] { 1000.7f, 1000.2f }, new[] { 1000.1f, 1000.3f },
            };
            var random = new Random(20261026);
            var checkedCount = 0;

            foreach (var monitors in layouts)
            {
                foreach (var size in sizes)
                {
                    for (var i = 0; i < 400; i++)
                    {
                        // 整数の位置と、0.25 刻みの位置を混ぜる
                        var x = (float)(random.Next(-20000, 20000) + (i % 2 == 0 ? 0 : random.Next(0, 4) * 0.25));
                        var y = (float)(random.Next(-20000, 20000) + (i % 2 == 0 ? 0 : random.Next(0, 4) * 0.25));
                        var width = size[0];
                        var height = size[1];

                        double cx = x + width / 2.0;
                        double cy = y + height / 2.0;
                        var alreadyOn = false;
                        var nearest = double.PositiveInfinity;
                        foreach (var m in monitors)
                        {
                            if (!IsValid(m))
                            {
                                continue;
                            }

                            alreadyOn |= CenterOn(m, x, y, width, height);
                            nearest = Math.Min(nearest, DistanceToRect(m, cx, cy));
                        }

                        float rx;
                        float ry;
                        var restored = WindowPlacement.TryRestore(x, y, width, height, monitors, out rx, out ry);

                        var where = "位置 " + x + ", " + y + " / サイズ " + width + "x" + height + " / モニター " + Describe(monitors);
                        Assert.That(restored, Is.True, where + ": 復元しなかった");

                        var landed = false;
                        foreach (var m in monitors)
                        {
                            landed |= IsValid(m) && CenterOn(m, rx, ry, width, height);
                        }

                        Assert.That(landed, Is.True, where + ": 返した位置 " + rx + ", " + ry + " の中心が有効なモニター上にない");

                        if (alreadyOn)
                        {
                            Assert.That(Bits(rx), Is.EqualTo(Bits(x)), where + ": x を変えた（実際 " + rx + "）");
                            Assert.That(Bits(ry), Is.EqualTo(Bits(y)), where + ": y を変えた（実際 " + ry + "）");
                        }
                        else
                        {
                            var dx = (double)rx - x;
                            var dy = (double)ry - y;
                            Assert.That(Math.Sqrt(dx * dx + dy * dy), Is.EqualTo(nearest).Within(1e-2), where + ": 移動量が最も近いモニターまでの距離でない");
                        }

                        checkedCount++;
                    }
                }
            }

            Assert.That(checkedCount, Is.EqualTo(layouts.Length * sizes.Length * 400));
        }
    }

    /// <summary>
    /// ウィンドウ位置を保存する時機。Begin で与えた位置を保存済みとし、保存済みと異なる位置が SettleSeconds 以上続けて観測され、
    /// そのときのウィンドウサイズが保存中のサイズ状態に対応していれば保存する。終了時は待たずに同じ条件を見る。
    /// </summary>
    public class PlacementSaverTests
    {
        [Test]
        public void SettleSeconds_IsOneSecond()
        {
            Assert.That(PlacementSaver.SettleSeconds, Is.EqualTo(1f));
        }

        // ---- Begin 前 ----

        [Test]
        public void Tick_ReturnsFalse_BeforeBegin()
        {
            var saver = new PlacementSaver();

            for (var i = 0; i <= 40; i++)
            {
                var now = i * 0.25f;
                var x = i < 20 ? 100f : 300f;
                Assert.That(saver.Tick(now, x, 200f, true), Is.False, "now " + now);
            }
        }

        [Test]
        public void ShouldSaveOnQuit_ReturnsFalse_BeforeBegin()
        {
            var saver = new PlacementSaver();

            Assert.That(saver.ShouldSaveOnQuit(100f, 200f, true), Is.False);
            saver.Tick(0f, 100f, 200f, true);
            saver.Tick(5f, 100f, 200f, true);
            Assert.That(saver.ShouldSaveOnQuit(100f, 200f, true), Is.False);
            Assert.That(saver.ShouldSaveOnQuit(-5f, 7f, true), Is.False);
        }

        // ---- 位置が動かない ----

        [Test]
        public void Tick_ReturnsFalse_WhilePositionStaysAtBegin()
        {
            var saver = new PlacementSaver();
            saver.Begin(100f, 200f);

            for (var i = 0; i <= 400; i++)
            {
                var now = 3f + i * 0.25f;
                Assert.That(saver.Tick(now, 100f, 200f, true), Is.False, "now " + now);
            }
        }

        // ---- 落ち着く前と後 ----

        [Test]
        public void Tick_ReturnsTrue_WhenNewPositionHasStayedForSettleSeconds()
        {
            var saver = new PlacementSaver();
            saver.Begin(100f, 200f);

            Assert.That(saver.Tick(1000f, 100f, 200f, true), Is.False, "まだ動いていない");
            Assert.That(saver.Tick(1000.25f, 140f, 200f, true), Is.False, "動いた直後");
            Assert.That(saver.Tick(1000.75f, 140f, 200f, true), Is.False, "0.5 秒");
            Assert.That(saver.Tick(1001.1875f, 140f, 200f, true), Is.False, "0.9375 秒");
            Assert.That(saver.Tick(1001.25f, 140f, 200f, true), Is.True, "1 秒ちょうど");
        }

        [Test]
        public void Tick_ReturnsFalse_JustBeforeSettleSeconds()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(2f, 10f, 0f, true), Is.False, "動いた直後");
            Assert.That(saver.Tick(2.999f, 10f, 0f, true), Is.False, "0.999 秒");
            Assert.That(saver.Tick(3f, 10f, 0f, true), Is.True, "1 秒ちょうど");
        }

        [Test]
        public void Tick_ReturnsTrue_WhenOnlyOneAxisChanged()
        {
            var onlyY = new PlacementSaver();
            onlyY.Begin(100f, 200f);
            Assert.That(onlyY.Tick(0f, 100f, 201f, true), Is.False, "y だけ動いた直後");
            Assert.That(onlyY.Tick(1f, 100f, 201f, true), Is.True, "y だけ動いて 1 秒");

            var onlyX = new PlacementSaver();
            onlyX.Begin(100f, 200f);
            Assert.That(onlyX.Tick(0f, 99f, 200f, true), Is.False, "x だけ動いた直後");
            Assert.That(onlyX.Tick(1f, 99f, 200f, true), Is.True, "x だけ動いて 1 秒");
        }

        [Test]
        public void Tick_ReturnsTrue_WhenNextObservationComesLongAfterMove()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0.5f, -300f, -40f, true), Is.False, "動いた直後");
            Assert.That(saver.Tick(30f, -300f, -40f, true), Is.True, "次の観測が 29.5 秒後");
        }

        [Test]
        public void Tick_MeasuresFromFirstObservation_NotFromBegin()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 0f, 0f, true), Is.False);
            Assert.That(saver.Tick(5f, 0f, 0f, true), Is.False, "Begin の位置のまま 5 秒");
            Assert.That(saver.Tick(5.5f, 10f, 0f, true), Is.False, "動いた直後");
            Assert.That(saver.Tick(6.25f, 10f, 0f, true), Is.False, "動いてから 0.75 秒");
            Assert.That(saver.Tick(6.5f, 10f, 0f, true), Is.True, "動いてから 1 秒");
        }

        [Test]
        public void Tick_RestartsWait_WhenPositionChangesWhileWaiting()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, true), Is.False, "A を観測");
            Assert.That(saver.Tick(0.75f, 20f, 0f, true), Is.False, "B に動いた");
            Assert.That(saver.Tick(1f, 20f, 0f, true), Is.False, "最初の移動から 1 秒、B は 0.25 秒");
            Assert.That(saver.Tick(1.5f, 20f, 0f, true), Is.False, "B は 0.75 秒");
            Assert.That(saver.Tick(1.75f, 20f, 0f, true), Is.True, "B は 1 秒");
        }

        [Test]
        public void Tick_RestartsWait_WhenOnlyYChangesWhileWaiting()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 5f, 5f, true), Is.False, "A を観測");
            Assert.That(saver.Tick(0.75f, 5f, 7f, true), Is.False, "y だけ動いて B");
            Assert.That(saver.Tick(1f, 5f, 7f, true), Is.False, "最初の移動から 1 秒、B は 0.25 秒");
            Assert.That(saver.Tick(1.5f, 5f, 7f, true), Is.False, "B は 0.75 秒");
            Assert.That(saver.Tick(1.75f, 5f, 7f, true), Is.True, "B は 1 秒");
        }

        [Test]
        public void Tick_RestartsWait_WhenOnlyXChangesWhileWaiting()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 5f, 5f, true), Is.False, "A を観測");
            Assert.That(saver.Tick(0.75f, 7f, 5f, true), Is.False, "x だけ動いて B");
            Assert.That(saver.Tick(1f, 7f, 5f, true), Is.False, "最初の移動から 1 秒、B は 0.25 秒");
            Assert.That(saver.Tick(1.75f, 7f, 5f, true), Is.True, "B は 1 秒");
        }

        [Test]
        public void Tick_RestartsWait_WhenPositionReturnsToEarlierUnsavedPosition()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, true), Is.False, "A を観測");
            Assert.That(saver.Tick(0.5f, 20f, 0f, true), Is.False, "B に動いた");
            Assert.That(saver.Tick(1f, 10f, 0f, true), Is.False, "A に戻った");
            Assert.That(saver.Tick(1.5f, 10f, 0f, true), Is.False, "最初に A を観測してから 1.5 秒、戻ってからは 0.5 秒");
            Assert.That(saver.Tick(1.9375f, 10f, 0f, true), Is.False, "戻ってから 0.9375 秒");
            Assert.That(saver.Tick(2f, 10f, 0f, true), Is.True, "戻ってから 1 秒");
        }

        [Test]
        public void Tick_RestartsWait_WhenMovingContinuouslyEveryFrame()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            var now = 0f;
            for (var frame = 1; frame <= 300; frame++)
            {
                now = frame / 64f;
                Assert.That(saver.Tick(now, frame, 0f, true), Is.False, "毎フレーム動いている frame " + frame);
            }

            Assert.That(saver.Tick(now + 0.5f, 300f, 0f, true), Is.False, "止まってから 0.5 秒");
            Assert.That(saver.Tick(now + 1f, 300f, 0f, true), Is.True, "止まってから 1 秒");
        }

        // ---- 同じ位置を二度保存しない ----

        [Test]
        public void Tick_ReturnsTrueOnlyOnce_ForSettledPosition()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            saver.Tick(0f, 10f, 0f, true);
            Assert.That(saver.Tick(1f, 10f, 0f, true), Is.True, "保存");

            for (var i = 1; i <= 40; i++)
            {
                var now = 1f + i * 0.25f;
                Assert.That(saver.Tick(now, 10f, 0f, true), Is.False, "保存した位置のまま now " + now);
            }
        }

        [Test]
        public void Tick_ReturnsFalse_WhenPositionReturnsToSavedPosition()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, true), Is.False, "動いた");
            Assert.That(saver.Tick(0.5f, 0f, 0f, true), Is.False, "Begin の位置に戻った");
            Assert.That(saver.Tick(5f, 0f, 0f, true), Is.False, "Begin の位置のまま 4.5 秒");
            Assert.That(saver.Tick(50f, 0f, 0f, true), Is.False, "Begin の位置のまま 49.5 秒");
        }

        [Test]
        public void Tick_RemembersLatestSavedPosition()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            saver.Tick(0f, 10f, 0f, true);
            Assert.That(saver.Tick(1f, 10f, 0f, true), Is.True, "A を保存");

            Assert.That(saver.Tick(1.5f, 20f, 0f, true), Is.False, "B に動いた直後");
            Assert.That(saver.Tick(2.4375f, 20f, 0f, true), Is.False, "B は 0.9375 秒");
            Assert.That(saver.Tick(2.5f, 20f, 0f, true), Is.True, "B は 1 秒");

            Assert.That(saver.Tick(3f, 10f, 0f, true), Is.False, "前に保存した A に戻った");
            Assert.That(saver.Tick(4f, 10f, 0f, true), Is.True, "A は保存済みでなくなっているので 1 秒で保存");
            Assert.That(saver.Tick(4.5f, 20f, 0f, true), Is.False, "B に戻った");
            Assert.That(saver.Tick(5.5f, 20f, 0f, true), Is.True, "B も 1 秒で保存");

            Assert.That(saver.Tick(6f, 0f, 0f, true), Is.False, "Begin の位置に戻った直後");
            Assert.That(saver.Tick(7f, 0f, 0f, true), Is.True, "Begin の位置も保存済みでなくなっている");
        }

        // ---- ウィンドウサイズ ----

        [Test]
        public void Tick_ReturnsFalse_WhileSizeDoesNotMatch()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            for (var i = 0; i <= 40; i++)
            {
                var now = i * 0.25f;
                Assert.That(saver.Tick(now, 10f, 0f, false), Is.False, "サイズが違う now " + now);
            }
        }

        [Test]
        public void Tick_ReturnsTrue_WhenSizeMatchesAgainAfterPositionSettled()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, false), Is.False, "動いた直後、サイズが違う");
            Assert.That(saver.Tick(2.5f, 10f, 0f, false), Is.False, "2.5 秒、サイズが違う");
            Assert.That(saver.Tick(3f, 10f, 0f, true), Is.True, "3 秒、サイズが合った（サイズが違った間も位置は落ち着いている）");
            Assert.That(saver.Tick(4f, 10f, 0f, true), Is.False, "保存済み");
        }

        [Test]
        public void Tick_WaitsSettleSeconds_WhenSizeMatchesBeforePositionSettled()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, false), Is.False, "動いた直後、サイズが違う");
            Assert.That(saver.Tick(0.5f, 10f, 0f, true), Is.False, "0.5 秒、サイズが合った");
            Assert.That(saver.Tick(1f, 10f, 0f, true), Is.True, "1 秒");
        }

        [Test]
        public void Tick_DoesNotRecordPosition_WhenSizeDoesNotMatch()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, false), Is.False);
            Assert.That(saver.Tick(5f, 10f, 0f, false), Is.False, "サイズが違うので保存しない");
            Assert.That(saver.Tick(5.5f, 0f, 0f, true), Is.False, "Begin の位置に戻った");
            Assert.That(saver.Tick(10f, 0f, 0f, true), Is.False, "保存済みは Begin の位置のまま");
            Assert.That(saver.Tick(10.5f, 10f, 0f, true), Is.False, "再び動いた直後");
            Assert.That(saver.Tick(11.5f, 10f, 0f, true), Is.True, "動いてから 1 秒");
        }

        // ---- 終了時 ----

        [Test]
        public void ShouldSaveOnQuit_ReturnsTrueWithoutWaiting_WhenPositionDiffersAndSizeMatches()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.ShouldSaveOnQuit(10f, 0f, true), Is.True, "観測なしで動いた位置");

            var waiting = new PlacementSaver();
            waiting.Begin(0f, 0f);
            Assert.That(waiting.Tick(0f, 0f, 5f, true), Is.False, "動いた直後");
            Assert.That(waiting.ShouldSaveOnQuit(0f, 5f, true), Is.True, "落ち着く前に終了");
        }

        [Test]
        public void ShouldSaveOnQuit_ReturnsFalse_WhenPositionIsSaved()
        {
            var atBegin = new PlacementSaver();
            atBegin.Begin(100f, 200f);
            Assert.That(atBegin.ShouldSaveOnQuit(100f, 200f, true), Is.False, "Begin の位置");

            var afterTick = new PlacementSaver();
            afterTick.Begin(0f, 0f);
            afterTick.Tick(0f, 10f, 0f, true);
            Assert.That(afterTick.Tick(1f, 10f, 0f, true), Is.True, "保存");
            Assert.That(afterTick.ShouldSaveOnQuit(10f, 0f, true), Is.False, "Tick で保存した位置");
        }

        [Test]
        public void ShouldSaveOnQuit_ReturnsFalse_WhenSizeDoesNotMatch()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.ShouldSaveOnQuit(10f, 0f, false), Is.False, "サイズが違う");
            Assert.That(saver.ShouldSaveOnQuit(10f, 0f, true), Is.True, "サイズが違ったときは保存済みにしない");
        }

        [Test]
        public void ShouldSaveOnQuit_RecordsPosition_WhenReturningTrue()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.ShouldSaveOnQuit(10f, 0f, true), Is.True, "1 回目");
            Assert.That(saver.ShouldSaveOnQuit(10f, 0f, true), Is.False, "同じ位置の 2 回目");
            Assert.That(saver.Tick(0f, 10f, 0f, true), Is.False, "保存した位置を観測");
            Assert.That(saver.Tick(5f, 10f, 0f, true), Is.False, "保存した位置のまま 5 秒");
            Assert.That(saver.ShouldSaveOnQuit(0f, 0f, true), Is.True, "Begin の位置は保存済みでなくなっている");
        }

        // ---- 有限でない位置 ----

        [TestCase(float.PositiveInfinity, 5f)]
        [TestCase(float.NegativeInfinity, 5f)]
        [TestCase(float.NaN, 5f)]
        [TestCase(5f, float.PositiveInfinity)]
        [TestCase(5f, float.NegativeInfinity)]
        [TestCase(5f, float.NaN)]
        public void Tick_NeverSaves_WhenPositionIsNotFinite(float x, float y)
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            for (var i = 0; i <= 40; i++)
            {
                var now = i * 0.25f;
                Assert.That(saver.Tick(now, x, y, true), Is.False, "now " + now);
            }

            Assert.That(saver.ShouldSaveOnQuit(x, y, true), Is.False, "終了時");
        }

        [TestCase(float.PositiveInfinity, 5f)]
        [TestCase(float.NegativeInfinity, 5f)]
        [TestCase(float.NaN, 5f)]
        [TestCase(5f, float.PositiveInfinity)]
        [TestCase(5f, float.NegativeInfinity)]
        [TestCase(5f, float.NaN)]
        public void ShouldSaveOnQuit_ReturnsFalse_WhenPositionIsNotFinite(float x, float y)
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.ShouldSaveOnQuit(x, y, true), Is.False, "有限でない位置");
            Assert.That(saver.ShouldSaveOnQuit(10f, 0f, true), Is.True, "有限でない位置は保存済みにしない");
        }

        // ---- 観測の持ち越し ----

        [Test]
        public void Begin_DiscardsPositionObservedBefore()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, true), Is.False, "A を観測");
            saver.Begin(20f, 0f);
            Assert.That(saver.Tick(1f, 10f, 0f, true), Is.False, "Begin し直した後に A を観測");
            Assert.That(saver.Tick(1.75f, 10f, 0f, true), Is.False, "Begin し直してから 0.75 秒");
            Assert.That(saver.Tick(2f, 10f, 0f, true), Is.True, "Begin し直した後の観測から 1 秒");
        }

        [Test]
        public void Tick_RestartsWait_AfterSavingOnQuit()
        {
            var saver = new PlacementSaver();
            saver.Begin(0f, 0f);

            Assert.That(saver.Tick(0f, 10f, 0f, true), Is.False, "A を観測");
            Assert.That(saver.ShouldSaveOnQuit(20f, 0f, true), Is.True, "終了時に B を保存");
            Assert.That(saver.Tick(1f, 10f, 0f, true), Is.False, "保存の後に A を観測");
            Assert.That(saver.Tick(1.75f, 10f, 0f, true), Is.False, "A は 0.75 秒");
            Assert.That(saver.Tick(2f, 10f, 0f, true), Is.True, "A は 1 秒");
        }
    }

    /// <summary>
    /// 起動時にウィンドウを復元する手順。呼び出し側は毎フレーム Next を 1 回呼び、返した 1 手だけを実行する。
    /// 復元する位置があれば「位置 → 大きさ」、無ければ「大きさ」だけを 1 巡として書き、大きさを書いた次の呼び出しで、
    /// そのとき読んだ大きさと位置（位置が無いときは大きさだけ）が目標と合っているかを見る。合っていれば終え、
    /// 合っていなければ次の巡を書き、MaxRounds 巡を終えても合わなければあきらめる。終えた後とあきらめた後は何も書かない。
    /// 最初の呼び出しと、位置を書いた次の呼び出しでは、渡された観測を見ない。Rounds は大きさを書いた回数。
    /// 各テストの仕様文は Description に書く。
    /// </summary>
    public class RestoreSequenceTests
    {
        // ---- ハーネス ----

        /// <summary>Next を呼ぶ時点で読んだ大きさと位置が、目標と合っているか。</summary>
        private readonly struct Observation
        {
            public Observation(bool size, bool position)
            {
                Size = size;
                Position = position;
            }

            public bool Size { get; }

            public bool Position { get; }

            public override string ToString()
            {
                return "大きさ" + (Size ? "○" : "×") + "位置" + (Position ? "○" : "×");
            }
        }

        private static readonly Observation Both = new Observation(true, true);
        private static readonly Observation SizeOnly = new Observation(true, false);
        private static readonly Observation PositionOnly = new Observation(false, true);
        private static readonly Observation Neither = new Observation(false, false);

        private static readonly Observation[] AllObservations = { Both, SizeOnly, PositionOnly, Neither };

        // 位置があるときに「合っていない」となる観測
        private static readonly Observation[] MismatchesWithPosition = { SizeOnly, PositionOnly, Neither };

        // 位置が無いときに「合っていない」となる観測（位置の観測は見ない）
        private static readonly Observation[] MismatchesWithoutPosition = { PositionOnly, Neither };

        private const RestoreStep None = RestoreStep.None;
        private const RestoreStep SetPosition = RestoreStep.SetPosition;
        private const RestoreStep SetSize = RestoreStep.SetSize;
        private const RestoreStep Done = RestoreStep.Done;
        private const RestoreStep GiveUp = RestoreStep.GiveUp;

        private static Observation[] Seq(params Observation[] observations)
        {
            return observations;
        }

        private static RestoreStep[] Steps(params RestoreStep[] steps)
        {
            return steps;
        }

        private static Observation[] Repeat(Observation observation, int count)
        {
            var observations = new Observation[count];
            for (var i = 0; i < count; i++)
            {
                observations[i] = observation;
            }

            return observations;
        }

        private static string Describe(IReadOnlyList<Observation> observations)
        {
            var parts = new List<string>();
            foreach (var o in observations)
            {
                parts.Add(o.ToString());
            }

            return "[" + string.Join(" ", parts) + "]";
        }

        private static string Describe(IReadOnlyList<RestoreStep> steps)
        {
            var parts = new List<string>();
            foreach (var s in steps)
            {
                parts.Add(s.ToString());
            }

            return "[" + string.Join(" ", parts) + "]";
        }

        /// <summary>観測を 1 つずつ Next に渡し、返った手を順に集める。</summary>
        private static List<RestoreStep> Feed(RestoreSequence sequence, IReadOnlyList<Observation> observations)
        {
            var steps = new List<RestoreStep>();
            foreach (var o in observations)
            {
                steps.Add(sequence.Next(o.Size, o.Position));
            }

            return steps;
        }

        /// <summary>新しい手順に観測を順に渡し、返った手が expected と一致することを確かめる。使った手順を返す。</summary>
        private static RestoreSequence AssertSteps(bool hasPosition, Observation[] observations, RestoreStep[] expected, string because)
        {
            Assert.That(observations.Length, Is.EqualTo(expected.Length), because + ": テストの観測と期待の長さが違う");

            var sequence = new RestoreSequence(hasPosition);
            var actual = Feed(sequence, observations);

            Assert.That(
                actual,
                Is.EqualTo(expected),
                because + "（位置 " + (hasPosition ? "あり" : "なし") + " / 観測 " + Describe(observations) + "）: 期待 " + Describe(expected) + "、実際 " + Describe(actual));
            return sequence;
        }

        private static string Where(bool hasPosition, IReadOnlyList<Observation> observations, IReadOnlyList<RestoreStep> steps)
        {
            return "位置 " + (hasPosition ? "あり" : "なし") + " / 観測 " + Describe(observations) + " / " + steps.Count + " 回目";
        }

        /// <summary>
        /// 観測の並びを総当たりする。長さは 2 × MaxRounds + 3 で、位置があるときに 3 巡してあきらめるまでの 7 回に、
        /// その後の呼び出し 2 回を足したもの。index の 4 進の各桁が、その回の観測（AllObservations の番号）になる。
        /// </summary>
        private const int ExhaustiveLength = 2 * 3 + 3;

        private static int ExhaustiveCount
        {
            get
            {
                var count = 1;
                for (var i = 0; i < ExhaustiveLength; i++)
                {
                    count *= AllObservations.Length;
                }

                return count;
            }
        }

        private static Observation[] ExhaustiveObservations(int index)
        {
            var observations = new Observation[ExhaustiveLength];
            for (var i = 0; i < ExhaustiveLength; i++)
            {
                observations[i] = AllObservations[index % AllObservations.Length];
                index /= AllObservations.Length;
            }

            return observations;
        }

        // ---- 最初の巡 ----

        [Test]
        [Description("復元する位置があるとき、最初の手は位置の書き込みで、その次が大きさの書き込みである")]
        public void Next_WritesPositionThenSize_WhenPositionExists()
        {
            foreach (var first in AllObservations)
            {
                foreach (var second in AllObservations)
                {
                    AssertSteps(true, Seq(first, second), Steps(SetPosition, SetSize), "最初の巡");
                }
            }
        }

        [Test]
        [Description("復元する位置が無いとき、位置は書かず、大きさだけを書く")]
        public void Next_WritesOnlySize_WhenNoPosition()
        {
            foreach (var first in AllObservations)
            {
                AssertSteps(false, Seq(first), Steps(SetSize), "最初の手");
            }

            // 合わないまま呼び続けても、位置を書く手は一度も返さない
            foreach (var mismatch in MismatchesWithoutPosition)
            {
                AssertSteps(
                    false,
                    Repeat(mismatch, 8),
                    Steps(SetSize, SetSize, SetSize, GiveUp, None, None, None, None),
                    "合わないまま呼び続ける");
            }
        }

        [Test]
        [Description("最初の呼び出しと、位置を書いた次の呼び出しでは、渡された観測は次の手に影響しない")]
        public void Next_IgnoresObservation_OnFirstCallAndRightAfterWritingPosition()
        {
            foreach (var o in AllObservations)
            {
                AssertSteps(true, Seq(o), Steps(SetPosition), "最初の呼び出し、位置あり");
                AssertSteps(false, Seq(o), Steps(SetSize), "最初の呼び出し、位置なし");

                // 1 巡目・2 巡目・3 巡目の、位置を書いた次の呼び出しに o を渡す
                AssertSteps(true, Seq(Both, o), Steps(SetPosition, SetSize), "1 巡目に位置を書いた次");
                AssertSteps(true, Seq(Both, Both, Neither, o), Steps(SetPosition, SetSize, SetPosition, SetSize), "2 巡目に位置を書いた次");
                AssertSteps(
                    true,
                    Seq(Both, Both, Neither, Both, SizeOnly, o),
                    Steps(SetPosition, SetSize, SetPosition, SetSize, SetPosition, SetSize),
                    "3 巡目に位置を書いた次");
            }
        }

        // ---- 大きさを書いた後の判定 ----

        [Test]
        [Description("大きさを書いた後に大きさと位置の両方が合っていれば、復元を終える")]
        public void Next_FinishesRestoring_WhenSizeAndPositionMatchAfterWritingSize()
        {
            foreach (var first in AllObservations)
            {
                foreach (var second in AllObservations)
                {
                    var sequence = AssertSteps(true, Seq(first, second, Both), Steps(SetPosition, SetSize, Done), "1 巡目で合う");
                    Assert.That(sequence.Rounds, Is.EqualTo(1), "1 巡で終えたときの巡の数");
                }
            }
        }

        [Test]
        [Description("大きさを書いた後に大きさが合っていなければ、位置と大きさをもう一度書く")]
        public void Next_WritesPositionAndSizeAgain_WhenSizeDoesNotMatchAfterWritingSize()
        {
            foreach (var mismatch in new[] { PositionOnly, Neither })
            {
                var sequence = AssertSteps(
                    true,
                    Seq(Both, Both, mismatch, Both, Both),
                    Steps(SetPosition, SetSize, SetPosition, SetSize, Done),
                    "1 巡目の大きさが合わない");
                Assert.That(sequence.Rounds, Is.EqualTo(2), "2 巡で終えたときの巡の数");
            }
        }

        [Test]
        [Description("大きさは合っているが位置が合っていなければ、位置と大きさをもう一度書く")]
        public void Next_WritesPositionAndSizeAgain_WhenOnlyPositionDoesNotMatchAfterWritingSize()
        {
            var sequence = AssertSteps(
                true,
                Seq(Both, Both, SizeOnly, Both, Both),
                Steps(SetPosition, SetSize, SetPosition, SetSize, Done),
                "1 巡目の位置だけが合わない");
            Assert.That(sequence.Rounds, Is.EqualTo(2), "2 巡で終えたときの巡の数");
        }

        [Test]
        [Description("復元する位置が無いとき、位置が合っていなくても、大きさを書いた後に大きさが合っていれば復元を終える")]
        public void Next_FinishesRestoring_WhenNoPositionAndSizeMatchesEvenIfPositionDoesNot()
        {
            foreach (var first in AllObservations)
            {
                foreach (var matched in new[] { Both, SizeOnly })
                {
                    var sequence = AssertSteps(false, Seq(first, matched), Steps(SetSize, Done), "位置なしで大きさが合う");
                    Assert.That(sequence.Rounds, Is.EqualTo(1), "1 巡で終えたときの巡の数");
                }
            }
        }

        [Test]
        [Description("復元する位置が無いとき、大きさを書いた後に大きさが合っていなければ、大きさだけをもう一度書く")]
        public void Next_WritesOnlySizeAgain_WhenNoPositionAndSizeDoesNotMatch()
        {
            var sequence = AssertSteps(
                false,
                Seq(Both, PositionOnly, Neither, SizeOnly),
                Steps(SetSize, SetSize, SetSize, Done),
                "位置なしで 2 回合わない");
            Assert.That(sequence.Rounds, Is.EqualTo(3), "3 巡で終えたときの巡の数");
        }

        /// <summary>matchRound 巡目の大きさを書いた後に初めて合う。それより前の巡は、合わない観測を順に使う。</summary>
        [TestCase(true, 1)]
        [TestCase(true, 2)]
        [TestCase(true, 3)]
        [TestCase(false, 1)]
        [TestCase(false, 2)]
        [TestCase(false, 3)]
        [Description("1 巡目から 3 巡目のどの巡で合っても、その巡で復元を終え、巡の数はそれまでに大きさを書いた回数（1 巡なら 1、3 巡なら 3）になる")]
        public void Next_FinishesRestoring_InTheRoundThatMatches(bool hasPosition, int matchRound)
        {
            var mismatches = hasPosition ? MismatchesWithPosition : MismatchesWithoutPosition;
            var observations = new List<Observation>();
            var expected = new List<RestoreStep>();
            var sequence = new RestoreSequence(hasPosition);

            Assert.That(sequence.Rounds, Is.EqualTo(0), "呼ぶ前の巡の数");

            for (var round = 1; round <= matchRound; round++)
            {
                // その巡の書き込みを返す呼び出し（判定の呼び出しを除く）に渡す観測は、どれでもよい
                if (round == 1)
                {
                    if (hasPosition)
                    {
                        observations.Add(Neither);
                        expected.Add(SetPosition);
                    }

                    observations.Add(Both);
                    expected.Add(SetSize);
                }
                else
                {
                    // 前の巡の判定。合わないので次の巡の最初の書き込みになる
                    observations.Add(mismatches[(round - 2) % mismatches.Length]);
                    if (hasPosition)
                    {
                        expected.Add(SetPosition);
                        observations.Add(Both);
                    }

                    expected.Add(SetSize);
                }
            }

            observations.Add(Both);
            expected.Add(Done);

            var actual = Feed(sequence, observations);

            var where = "位置 " + (hasPosition ? "あり" : "なし") + " / " + matchRound + " 巡目で合う / 観測 " + Describe(observations);
            Assert.That(actual, Is.EqualTo(expected), where + ": 期待 " + Describe(expected) + "、実際 " + Describe(actual));
            Assert.That(sequence.Rounds, Is.EqualTo(matchRound), where + ": 巡の数");
        }

        // ---- あきらめる ----

        [Test]
        [Description("3 巡しても合わなければ、復元をあきらめて終える（それ以上は書かない）")]
        public void Next_GivesUp_WhenStillMismatchedAfterThreeRounds()
        {
            foreach (var mismatch in MismatchesWithPosition)
            {
                var sequence = AssertSteps(
                    true,
                    Seq(Neither, Neither, mismatch, Neither, mismatch, Neither, mismatch, Both, Both),
                    Steps(SetPosition, SetSize, SetPosition, SetSize, SetPosition, SetSize, GiveUp, None, None),
                    "毎巡同じ合わなさ");
                Assert.That(sequence.Rounds, Is.EqualTo(3), "あきらめたときの巡の数");
                Assert.That(RestoreSequence.MaxRounds, Is.EqualTo(3), "巡の上限");
            }

            // 巡ごとに合わない理由が違う
            AssertSteps(
                true,
                Seq(Both, Both, SizeOnly, Both, PositionOnly, Both, Neither, Both),
                Steps(SetPosition, SetSize, SetPosition, SetSize, SetPosition, SetSize, GiveUp, None),
                "巡ごとに違う合わなさ");

            // 位置が無いときは大きさを 3 回書いてあきらめる
            foreach (var mismatch in MismatchesWithoutPosition)
            {
                var sequence = AssertSteps(
                    false,
                    Seq(Both, mismatch, mismatch, mismatch, Both, Both),
                    Steps(SetSize, SetSize, SetSize, GiveUp, None, None),
                    "位置なしで 3 回合わない");
                Assert.That(sequence.Rounds, Is.EqualTo(3), "位置なしであきらめたときの巡の数");
            }
        }

        // ---- 終えた後 ----

        [Test]
        [Description("復元を終えた後、または、あきらめた後は、何度呼んでも何も書かない")]
        public void Next_WritesNothing_AfterFinishingOrGivingUp()
        {
            var cases = new[]
            {
                new { HasPosition = true, Lead = Seq(Both, Both, Both), Last = Done, Rounds = 1, Label = "位置ありで終えた" },
                new { HasPosition = true, Lead = Seq(Both, Both, Neither, Both, Neither, Both, Neither), Last = GiveUp, Rounds = 3, Label = "位置ありであきらめた" },
                new { HasPosition = false, Lead = Seq(Both, SizeOnly), Last = Done, Rounds = 1, Label = "位置なしで終えた" },
                new { HasPosition = false, Lead = Seq(Both, Neither, Neither, Neither), Last = GiveUp, Rounds = 3, Label = "位置なしであきらめた" },
            };

            foreach (var c in cases)
            {
                var sequence = new RestoreSequence(c.HasPosition);
                var lead = Feed(sequence, c.Lead);
                Assert.That(lead[lead.Count - 1], Is.EqualTo(c.Last), c.Label + ": 終わりの手（実際 " + Describe(lead) + "）");

                for (var i = 0; i < 40; i++)
                {
                    var o = AllObservations[i % AllObservations.Length];
                    Assert.That(sequence.Next(o.Size, o.Position), Is.EqualTo(None), c.Label + ": 終えた後 " + (i + 1) + " 回目（" + o + "）");
                }

                Assert.That(sequence.Rounds, Is.EqualTo(c.Rounds), c.Label + ": 終えた後も巡の数は変わらない");
            }
        }

        // ---- 観測の並びの総当たり ----

        [Test]
        [Description("観測がどう並んでも、位置と大きさの書き込みは、位置があるとき合わせて 6 回、無いとき 3 回までで、その間に終えるかあきらめる")]
        public void Next_BoundsWritesAndAlwaysEnds_ForEveryObservationOrder()
        {
            var checkedCount = 0;

            foreach (var hasPosition in new[] { true, false })
            {
                var maxWrites = hasPosition ? 6 : 3;

                for (var index = 0; index < ExhaustiveCount; index++)
                {
                    var observations = ExhaustiveObservations(index);
                    var steps = Feed(new RestoreSequence(hasPosition), observations);

                    var writes = 0;
                    var positionWrites = 0;
                    var ended = false;
                    foreach (var step in steps)
                    {
                        if (step == SetPosition || step == SetSize)
                        {
                            writes++;
                        }

                        if (step == SetPosition)
                        {
                            positionWrites++;
                        }

                        ended |= step == Done || step == GiveUp;
                    }

                    if (writes > maxWrites || (!hasPosition && positionWrites > 0) || !ended)
                    {
                        Assert.Fail(
                            "位置 " + (hasPosition ? "あり" : "なし") + " / 観測 " + Describe(observations) + ": 手 " + Describe(steps)
                            + "（書き込み " + writes + " 回、位置 " + positionWrites + " 回、終わり " + (ended ? "あり" : "なし") + "）");
                    }

                    checkedCount++;
                }
            }

            Assert.That(checkedCount, Is.EqualTo(2 * ExhaustiveCount));
            Assert.That(checkedCount, Is.GreaterThan(0));
        }

        /// <summary>
        /// 毎回の手を、それまでの手とその回の観測だけから決まる期待と比べる。最初は位置があれば位置、無ければ大きさ。
        /// 位置の次は大きさ。大きさの次は、合っていれば終える、合っておらず巡が残っていれば次の巡の最初の書き込み、
        /// 巡が残っていなければあきらめる。終えた後とあきらめた後は何もしない。巡の数は大きさを書いた回数と比べる。
        /// </summary>
        [Test]
        [Description("観測がどう並んでも、復元を終えるのは、最後に大きさを書いた後の観測が（位置があるときは大きさと位置の両方、無いときは大きさが）合っているときに限る")]
        public void Next_FinishesOnlyWhenObservationAfterLastSizeWriteMatches_ForEveryObservationOrder()
        {
            var checkedCount = 0;
            var doneCount = 0;
            var giveUpCount = 0;

            foreach (var hasPosition in new[] { true, false })
            {
                for (var index = 0; index < ExhaustiveCount; index++)
                {
                    var observations = ExhaustiveObservations(index);
                    var sequence = new RestoreSequence(hasPosition);

                    var first = true;
                    var previous = None;
                    var sizeWrites = 0;
                    var steps = new List<RestoreStep>();

                    foreach (var o in observations)
                    {
                        var step = sequence.Next(o.Size, o.Position);
                        steps.Add(step);

                        var matched = o.Size && (!hasPosition || o.Position);
                        RestoreStep expected;
                        if (first)
                        {
                            expected = hasPosition ? SetPosition : SetSize;
                        }
                        else if (previous == SetPosition)
                        {
                            expected = SetSize;
                        }
                        else if (previous == SetSize)
                        {
                            if (matched)
                            {
                                expected = Done;
                            }
                            else if (sizeWrites < 3)
                            {
                                expected = hasPosition ? SetPosition : SetSize;
                            }
                            else
                            {
                                expected = GiveUp;
                            }
                        }
                        else
                        {
                            expected = None;
                        }

                        if (step == SetSize)
                        {
                            sizeWrites++;
                        }

                        if (step != expected)
                        {
                            Assert.Fail(Where(hasPosition, observations, steps) + ": 期待 " + expected + "、実際 " + Describe(steps));
                        }

                        if (step == Done && !(previous == SetSize && matched))
                        {
                            Assert.Fail(Where(hasPosition, observations, steps) + ": 大きさを書いた後の観測が合っていないのに終えた " + Describe(steps));
                        }

                        // 位置を書いた直後は巡の数を見ない（巡を始めたが大きさはまだ書いていない）
                        if (step != SetPosition && sequence.Rounds != sizeWrites)
                        {
                            Assert.Fail(
                                Where(hasPosition, observations, steps) + ": 巡の数 " + sequence.Rounds + "、大きさを書いた回数 " + sizeWrites + " " + Describe(steps));
                        }

                        if (step == Done)
                        {
                            doneCount++;
                        }
                        else if (step == GiveUp)
                        {
                            giveUpCount++;
                        }

                        first = false;
                        previous = step;
                    }

                    checkedCount++;
                }
            }

            // 総当たりの中に、終える並びとあきらめる並びの両方が含まれていること
            Assert.That(checkedCount, Is.EqualTo(2 * ExhaustiveCount));
            Assert.That(doneCount, Is.GreaterThan(0), "終えた並びが無い");
            Assert.That(giveUpCount, Is.GreaterThan(0), "あきらめた並びが無い");
        }
    }

    /// <summary>
    /// 実行中に拡大率の違うモニターへ動いたとき、ウィンドウの大きさを size state に書き直すかどうかの判定。呼び出し側は毎フレーム Observe を 1 回呼び、
    /// true なら size state の大きさをウィンドウに書く。拡大率・大きさ・size state のどれかが有限の正の値でない呼び出しは false で、何も覚えない。
    /// 最初の有効な呼び出しは拡大率を覚えるだけで、以後、拡大率が前回の有効な呼び出しと違えば、その変化（前 → 後、時刻）を覚える（前の変化は置き換える）。
    /// 覚えた変化は PendingSeconds（2 秒。ちょうど 2 秒はまだ有効）を過ぎると忘れる。変化を覚えている間に、大きさが size state と合っておらず（幅・高さとも 1px 以内なら合っている）、
    /// 幅・高さがどちらも size state × 後/前 と Tolerance（2px）以内で一致すれば true。ただし直近 RewriteWindowSeconds（1 秒）の間に MaxRewrites（4）回 true を返していれば false。
    /// true を返しても覚えた変化は忘れない。From・To は最後に検出した変化の前と後の拡大率で、変化を一度も検出していなければ 0。
    /// </summary>
    public class ScaleChangeResizeTests
    {
        // ---- ハーネス ----

        private const float BigWidth = 2048f;
        private const float BigHeight = 1536f;
        private const float NormalWidth = 1536f;
        private const float NormalHeight = 1024f;
        private const float SmallWidth = 768f;
        private const float SmallHeight = 512f;

        // 拡大率が変わったとみなす時刻。テストの時刻はこれを起点にする
        private const float ChangedAt = 10f;

        private const float Frame = 1f / 60f;

        private static readonly float[] Scales = { 1f, 1.25f, 1.5f, 1.75f, 2f };

        private static readonly float[][] States =
        {
            new[] { BigWidth, BigHeight },
            new[] { NormalWidth, NormalHeight },
            new[] { SmallWidth, SmallHeight },
        };

        // 有限の正の値でない値。-0f は 0 と等しいが符号が違う
        private static readonly float[] NotPositiveFinite = { 0f, -0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };

        private static readonly string[] ArgumentNames = { "拡大率", "幅", "高さ", "size state の幅", "size state の高さ" };

        /// <summary>拡大率 scale で、大きさが size state のまま最初の呼び出しをした判定を返す。</summary>
        private static ScaleChangeResize Started(float scale, float stateWidth, float stateHeight, float now)
        {
            var resize = new ScaleChangeResize();
            Assert.That(resize.Observe(now, scale, stateWidth, stateHeight, stateWidth, stateHeight), Is.False, "最初の呼び出し（拡大率 " + scale + "）");
            return resize;
        }

        /// <summary>
        /// 時刻 ChangedAt - 1 に拡大率 from で始め、時刻 ChangedAt に拡大率が to に変わった判定を返す。どちらの呼び出しも大きさは size state のまま。
        /// </summary>
        private static ScaleChangeResize Changed(float from, float to, float stateWidth, float stateHeight)
        {
            var resize = Started(from, stateWidth, stateHeight, ChangedAt - 1f);
            Assert.That(
                resize.Observe(ChangedAt, to, stateWidth, stateHeight, stateWidth, stateHeight),
                Is.False,
                "拡大率が " + from + " → " + to + " に変わった呼び出し（大きさは size state のまま）");
            return resize;
        }

        /// <summary>5 つの引数のうち index 番目（ArgumentNames の順）だけを bad に差し替えて Observe を呼ぶ。</summary>
        private static bool ObserveWithBad(
            ScaleChangeResize resize, float now, float scale, float width, float height, float stateWidth, float stateHeight, int index, float bad)
        {
            var arguments = new[] { scale, width, height, stateWidth, stateHeight };
            arguments[index] = bad;
            return resize.Observe(now, arguments[0], arguments[1], arguments[2], arguments[3], arguments[4]);
        }

        private static string Size(float width, float height)
        {
            return width + "x" + height;
        }

        private static string Bad(int index, float bad)
        {
            return ArgumentNames[index] + " = " + bad + (bad == 0f && float.IsNegativeInfinity(1f / bad) ? "（-0）" : string.Empty);
        }

        // ---- 書き直すとき ----

        [Test]
        [Description("拡大率が変わり、大きさが size state にその比を掛けた値になったとき、大きさを書き直す")]
        public void Observe_Rewrites_WhenSizeBecomesStateTimesScaleRatio()
        {
            // 前 / 後 / size state / 大きさ。Unity の丸め方（切り捨て・四捨五入）のどちらの値でも書き直す
            var cases = new[]
            {
                new[] { 1.5f, 1.25f, BigWidth, BigHeight, 1706f, 1280f },       // 1706.67 x 1280 の切り捨て（実機で起きた値）
                new[] { 1.5f, 1.25f, BigWidth, BigHeight, 1707f, 1280f },       // 同じく四捨五入
                new[] { 1.25f, 1.5f, BigWidth, BigHeight, 2458f, 1843f },       // 2457.6 x 1843.2 の四捨五入（実機で起きた値）
                new[] { 1.25f, 1.5f, BigWidth, BigHeight, 2457f, 1843f },       // 同じく切り捨て
                new[] { 1f, 1.5f, BigWidth, BigHeight, 3072f, 2304f },          // 割り切れる（実機で起きた値）
                new[] { 2f, 1f, BigWidth, BigHeight, 1024f, 768f },
                new[] { 1.75f, 1.25f, BigWidth, BigHeight, 1462f, 1097f },      // 1462.86 x 1097.14
                new[] { 1.75f, 1.25f, BigWidth, BigHeight, 1463f, 1097f },
                new[] { 1.25f, 1.75f, BigWidth, BigHeight, 2867f, 2150f },      // 2867.2 x 2150.4
                new[] { 1.5f, 1.25f, NormalWidth, NormalHeight, 1280f, 853f },  // 1280 x 853.33
                new[] { 1.5f, 1.25f, NormalWidth, NormalHeight, 1280f, 854f },
                new[] { 1f, 2f, SmallWidth, SmallHeight, 1536f, 1024f },
                new[] { 2f, 1.25f, SmallWidth, SmallHeight, 480f, 320f },
            };

            foreach (var c in cases)
            {
                var from = c[0];
                var to = c[1];
                var where = from + " → " + to + " / size state " + Size(c[2], c[3]) + " / 大きさ " + Size(c[4], c[5]);

                // 拡大率と大きさが同じフレームで変わる
                var resize = Started(from, c[2], c[3], 0f);
                Assert.That(resize.Observe(Frame, to, c[4], c[5], c[2], c[3]), Is.True, where);
                Assert.That(resize.From, Is.EqualTo(from), where + ": From");
                Assert.That(resize.To, Is.EqualTo(to), where + ": To");
            }
        }

        [Test]
        [Description("大きさが size state にその比を掛けた値と、幅・高さとも 2px 以内（ちょうど 2px を含む）で一致すれば書き直す")]
        public void Observe_Rewrites_WhenSizeIsWithinTwoPixelsOfStateTimesScaleRatio()
        {
            // 比を掛けた値が割り切れる組み合わせで、ちょうど 2px の差を作る
            var cases = new[]
            {
                new[] { 1f, 1.5f, BigWidth, BigHeight, 3072f, 2304f },
                new[] { 2f, 1f, SmallWidth, SmallHeight, 384f, 256f },
            };
            var offsets = new[] { -2f, -1.5f, 0f, 1.5f, 2f };

            foreach (var c in cases)
            {
                foreach (var dw in offsets)
                {
                    foreach (var dh in offsets)
                    {
                        var width = c[4] + dw;
                        var height = c[5] + dh;
                        var where = c[0] + " → " + c[1] + " / size state " + Size(c[2], c[3]) + " / 大きさ " + Size(width, height);

                        var resize = Changed(c[0], c[1], c[2], c[3]);
                        Assert.That(resize.Observe(ChangedAt + 0.5f, c[1], width, height, c[2], c[3]), Is.True, where);
                    }
                }
            }
        }

        [Test]
        [Description("書き直した後も、拡大率の変化から 2 秒の間は、大きさがまた比を掛けた値になれば書き直す")]
        public void Observe_RewritesAgain_WhenSizeChangesBackWithinPendingSeconds()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);

            Assert.That(resize.Observe(ChangedAt + 0.25f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "1 回目");
            Assert.That(resize.Observe(ChangedAt + 0.5f, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "書き直した大きさ");
            Assert.That(resize.Observe(ChangedAt + 1.5f, 1.25f, 1707f, 1280f, BigWidth, BigHeight), Is.True, "大きさがまた比を掛けた値になった");
            Assert.That(resize.Observe(ChangedAt + 2f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "変化からちょうど 2 秒");
        }

        [Test]
        [Description("拡大率が変わってから大きさが変わるまでに数フレームの遅れがあっても、2 秒以内なら書き直す")]
        public void Observe_Rewrites_WhenSizeChangesWithinPendingSecondsAfterScaleChange()
        {
            // 0 は拡大率が変わったのと同じ時刻の次の呼び出し。2 はちょうど 2 秒で、まだ有効
            var delays = new[] { 0f, Frame, 2f * Frame, 0.1f, 0.5f, 1f, 1.5f, 1.999f, 2f };

            foreach (var delay in delays)
            {
                var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                var end = ChangedAt + delay;

                // 大きさが変わるまでの毎フレームは size state のまま
                for (var k = 1; ChangedAt + k * Frame < end; k++)
                {
                    Assert.That(
                        resize.Observe(ChangedAt + k * Frame, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight),
                        Is.False,
                        "遅れ " + delay + " 秒 / " + k + " フレーム目（大きさは size state のまま）");
                }

                Assert.That(resize.Observe(end, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "遅れ " + delay + " 秒");
            }
        }

        // ---- 書き直さないとき ----

        [Test]
        [Description("拡大率が変わっても、大きさが size state のままなら書き直さない")]
        public void Observe_DoesNotRewrite_WhenSizeStaysAtState()
        {
            foreach (var state in States)
            {
                foreach (var from in Scales)
                {
                    foreach (var to in Scales)
                    {
                        if (from == to)
                        {
                            continue;
                        }

                        var where = from + " → " + to + " / size state " + Size(state[0], state[1]);
                        var resize = Changed(from, to, state[0], state[1]);
                        for (var k = 1; k <= 10; k++)
                        {
                            Assert.That(resize.Observe(ChangedAt + k * 0.1f, to, state[0], state[1], state[0], state[1]), Is.False, where + " / " + k + " 回目");
                        }

                        // 同じ変化の後、大きさが比を掛けた値になれば書き直す
                        var width = (float)Math.Round((double)state[0] * to / from);
                        var height = (float)Math.Round((double)state[1] * to / from);
                        Assert.That(resize.Observe(ChangedAt + 1.5f, to, width, height, state[0], state[1]), Is.True, where + " / 大きさ " + Size(width, height));
                    }
                }
            }
        }

        [Test]
        [Description("拡大率が変わっても、大きさが size state と幅・高さとも 1px 以内なら、比を掛けた値と 2px 以内で一致していても書き直さない")]
        public void Observe_DoesNotRewrite_WhenSizeIsWithinOnePixelOfState()
        {
            // 比を 1 に近くして、size state と比を掛けた値（2050 x 1537.5）を 2px 以内に並べる
            const float from = 1f;
            const float to = 1.0009765625f;

            var matchesState = new[]
            {
                new[] { BigWidth, BigHeight },
                new[] { 2049f, 1537f },      // size state との差がちょうど 1px
                new[] { 2049f, 1536.5f },
                new[] { 2048.5f, 1537f },
            };
            foreach (var size in matchesState)
            {
                var resize = Changed(from, to, BigWidth, BigHeight);
                Assert.That(resize.Observe(ChangedAt + 0.5f, to, size[0], size[1], BigWidth, BigHeight), Is.False, "大きさ " + Size(size[0], size[1]));
            }

            // 幅・高さのどちらかが size state と 1px を超えて違えば、合っていない
            var differsFromState = new[]
            {
                new[] { 2050f, 1537.5f },
                new[] { 2049.5f, 1537f },
                new[] { 2049f, 1537.5f },
            };
            foreach (var size in differsFromState)
            {
                var resize = Changed(from, to, BigWidth, BigHeight);
                Assert.That(resize.Observe(ChangedAt + 0.5f, to, size[0], size[1], BigWidth, BigHeight), Is.True, "大きさ " + Size(size[0], size[1]));
            }
        }

        [Test]
        [Description("拡大率が変わっても、大きさが size state にその比を掛けた値でなければ書き直さない（大画面モードのようにモニター全体へ広げた場合）")]
        public void Observe_DoesNotRewrite_WhenSizeIsNotStateTimesScaleRatio()
        {
            var sizes = new[]
            {
                new[] { 3840f, 2160f },   // 大画面モードで 4K モニター全体（縦横比が違う）
                new[] { 2560f, 1440f },   // 同じく WQHD
                new[] { 1920f, 1080f },
                new[] { 4096f, 3072f },   // size state の 2 倍（縦横比は同じで倍率が違う）
                new[] { 1024f, 768f },    // size state の 0.5 倍
                new[] { 2560f, 1920f },   // size state × 後（前で割っていない）
                new[] { 2458f, 1843f },   // size state × 前/後（逆の比）
                new[] { 1706f, 1536f },   // 幅だけ合う
                new[] { 2048f, 1280f },   // 高さだけ合う
            };

            foreach (var size in sizes)
            {
                var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                Assert.That(resize.Observe(ChangedAt + 0.5f, 1.25f, size[0], size[1], BigWidth, BigHeight), Is.False, "大きさ " + Size(size[0], size[1]));

                // 同じ変化の後、比を掛けた値になれば書き直す
                Assert.That(resize.Observe(ChangedAt + 0.75f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "大きさ " + Size(size[0], size[1]) + " の後に 1706x1280");
            }
        }

        [Test]
        [Description("大きさが size state にその比を掛けた値と、幅・高さのどちらかでも 2px を超えて違えば書き直さない")]
        public void Observe_DoesNotRewrite_WhenWidthOrHeightIsMoreThanTwoPixelsOff()
        {
            var cases = new[]
            {
                new[] { 1f, 1.5f, BigWidth, BigHeight, 3072f, 2304f },
                new[] { 2f, 1f, SmallWidth, SmallHeight, 384f, 256f },
            };
            var inside = new[] { -2f, 0f, 2f };
            var outside = new[] { -3f, -2.5f, 2.5f, 3f };

            foreach (var c in cases)
            {
                var where = c[0] + " → " + c[1] + " / size state " + Size(c[2], c[3]);
                foreach (var off in outside)
                {
                    foreach (var ok in inside)
                    {
                        foreach (var size in new[] { new[] { c[4] + off, c[5] + ok }, new[] { c[4] + ok, c[5] + off } })
                        {
                            var resize = Changed(c[0], c[1], c[2], c[3]);
                            Assert.That(resize.Observe(ChangedAt + 0.5f, c[1], size[0], size[1], c[2], c[3]), Is.False, where + " / 大きさ " + Size(size[0], size[1]));

                            Assert.That(resize.Observe(ChangedAt + 0.75f, c[1], c[4], c[5], c[2], c[3]), Is.True, where + " / 大きさ " + Size(size[0], size[1]) + " の後に比を掛けた値");
                        }
                    }

                    foreach (var other in outside)
                    {
                        var resize = Changed(c[0], c[1], c[2], c[3]);
                        Assert.That(resize.Observe(ChangedAt + 0.5f, c[1], c[4] + off, c[5] + other, c[2], c[3]), Is.False, where + " / 大きさ " + Size(c[4] + off, c[5] + other));
                    }
                }
            }
        }

        [Test]
        [Description("拡大率が変わっていなければ、大きさが size state と違っても書き直さない")]
        public void Observe_DoesNotRewrite_WhenScaleHasNotChanged()
        {
            var sizes = new[]
            {
                new[] { 1706f, 1280f },
                new[] { 2458f, 1843f },
                new[] { 3072f, 2304f },
                new[] { 1024f, 768f },
                new[] { 3840f, 2160f },
            };

            // 最初の呼び出しは、大きさが何であっても書き直さない
            foreach (var size in sizes)
            {
                var resize = new ScaleChangeResize();
                Assert.That(resize.Observe(0f, 1.25f, size[0], size[1], BigWidth, BigHeight), Is.False, "最初の呼び出し / 大きさ " + Size(size[0], size[1]));
            }

            // 拡大率が同じまま、大きさだけが変わる
            var unchanged = Started(1.5f, BigWidth, BigHeight, 0f);
            var now = 0f;
            for (var round = 0; round < 3; round++)
            {
                foreach (var size in sizes)
                {
                    now += 0.25f;
                    Assert.That(unchanged.Observe(now, 1.5f, size[0], size[1], BigWidth, BigHeight), Is.False, "拡大率 1.5 のまま / 大きさ " + Size(size[0], size[1]));
                }
            }

            Assert.That(unchanged.From, Is.EqualTo(0f), "変化を検出していない From");
            Assert.That(unchanged.To, Is.EqualTo(0f), "変化を検出していない To");

            // 同じ判定で拡大率が変われば書き直す
            Assert.That(unchanged.Observe(now + 0.25f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "拡大率が 1.5 → 1.25 に変わった");
        }

        [Test]
        [Description("拡大率が変わってから 2 秒を過ぎた後に大きさが変わっても、書き直さない")]
        public void Observe_DoesNotRewrite_WhenSizeChangesAfterPendingSeconds()
        {
            var delays = new[] { 2.001f, 2.5f, 3f, 10f };

            foreach (var delay in delays)
            {
                // 間の呼び出しが無い
                var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                Assert.That(resize.Observe(ChangedAt + delay, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "遅れ " + delay + " 秒（間の呼び出しなし）");

                // 間に毎 0.25 秒、size state の大きさで呼ぶ
                var framed = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                for (var t = ChangedAt + 0.25f; t < ChangedAt + delay; t += 0.25f)
                {
                    Assert.That(framed.Observe(t, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "遅れ " + delay + " 秒 / 時刻 " + t);
                }

                Assert.That(framed.Observe(ChangedAt + delay, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "遅れ " + delay + " 秒（間の呼び出しあり）");

                // 期限を過ぎた後でも、拡大率がまた変われば、その変化で書き直す
                Assert.That(
                    framed.Observe(ChangedAt + delay + 1f, 1f, 1638f, 1229f, BigWidth, BigHeight),
                    Is.True,
                    "遅れ " + delay + " 秒の後に 1.25 → 1.0（1638.4 x 1228.8）");
            }

            // 同じ遅れでも、ちょうど 2 秒なら書き直す
            var atLimit = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(atLimit.Observe(ChangedAt + 2f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "遅れ 2 秒");
        }

        [Test]
        [Description("拡大率が変わった後に同じ拡大率のまま呼び続けても、2 秒の期限は拡大率が変わった時点から数える")]
        public void Observe_CountsPendingSecondsFromTheScaleChange_WhenScaleStaysTheSame()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            for (var t = ChangedAt + 0.5f; t <= ChangedAt + 2f; t += 0.5f)
            {
                Assert.That(resize.Observe(t, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "時刻 " + t + "（拡大率 1.25 のまま）");
            }

            Assert.That(resize.Observe(ChangedAt + 2.25f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "変化から 2.25 秒");

            // 同じ呼び方で、ちょうど 2 秒なら書き直す
            var atLimit = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            for (var t = ChangedAt + 0.5f; t < ChangedAt + 2f; t += 0.5f)
            {
                Assert.That(atLimit.Observe(t, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "時刻 " + t + "（拡大率 1.25 のまま）");
            }

            Assert.That(atLimit.Observe(ChangedAt + 2f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "変化からちょうど 2 秒");
        }

        // ---- 書き直す回数の上限 ----

        [Test]
        [Description("1 秒の間に 4 回書き直した後は、その 1 秒が過ぎるまで書き直さない")]
        public void Observe_StopsRewriting_AfterFourRewritesWithinOneSecond()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);

            Assert.That(resize.Observe(ChangedAt, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "1 回目（時刻 10）");
            Assert.That(resize.Observe(ChangedAt + 0.25f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "2 回目（時刻 10.25）");
            Assert.That(resize.Observe(ChangedAt + 0.5f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "3 回目（時刻 10.5）");
            Assert.That(resize.Observe(ChangedAt + 0.75f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "4 回目（時刻 10.75）");
            Assert.That(resize.Observe(ChangedAt + 0.875f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "5 回目（時刻 10.875）");
            Assert.That(resize.Observe(ChangedAt + 0.9375f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 10.9375");

            // 1 回目からちょうど 1 秒で 1 回目が数から外れる。書き直さなかった呼び出しは数えない
            Assert.That(resize.Observe(ChangedAt + 1f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "時刻 11（1 回目から 1 秒）");
            Assert.That(resize.Observe(ChangedAt + 1.125f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 11.125（10.25 から 1 秒たっていない）");
            Assert.That(resize.Observe(ChangedAt + 1.25f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "時刻 11.25（2 回目から 1 秒）");
        }

        [Test]
        [Description("同じ時刻に続けて呼んでも、書き直すのは 4 回までで、1 秒たてばまた書き直す")]
        public void Observe_StopsRewriting_AfterFourRewritesAtTheSameTime()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            var first = ChangedAt + 0.5f;

            for (var n = 1; n <= 4; n++)
            {
                Assert.That(resize.Observe(first, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "時刻 " + first + " の " + n + " 回目");
            }

            for (var n = 5; n <= 7; n++)
            {
                Assert.That(resize.Observe(first, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 " + first + " の " + n + " 回目");
            }

            Assert.That(resize.Observe(first + 0.999f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "0.999 秒後");

            var second = first + 1f;
            for (var n = 1; n <= 4; n++)
            {
                Assert.That(resize.Observe(second, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "1 秒後の " + n + " 回目");
            }

            Assert.That(resize.Observe(second, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "1 秒後の 5 回目");
        }

        // ---- 上限で止めたことの通知（Capped） ----

        /// <summary>
        /// 拡大率 1.5 → 1.25 の変化の後、時刻 ChangedAt + 0.5 から 0.125 秒おきに比を掛けた大きさで 4 回書き直し、5 回目（ChangedAt + 1）を上限で止めた判定を返す。
        /// </summary>
        private static ScaleChangeResize CappedAfterFourRewrites()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            for (var n = 0; n < 4; n++)
            {
                Assert.That(resize.Observe(ChangedAt + 0.5f + n * 0.125f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "準備: " + (n + 1) + " 回目の書き直し");
            }

            Assert.That(resize.Observe(ChangedAt + 1f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "準備: 5 回目");
            Assert.That(resize.Capped, Is.True, "準備: 5 回目の直後の Capped");
            return resize;
        }

        [Test]
        [Description("1 秒の間に 4 回書き直した後、ほかの条件をすべて満たしているのに上限だけが理由で書き直さなかった呼び出しの直後に限り、上限で止めたことを示す")]
        public void Capped_IsTrue_OnlyAfterCallRefusedByRewriteLimit()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            var times = new[] { ChangedAt, ChangedAt + 0.25f, ChangedAt + 0.5f, ChangedAt + 0.75f };
            for (var n = 0; n < times.Length; n++)
            {
                Assert.That(resize.Observe(times[n], 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, (n + 1) + " 回目（時刻 " + times[n] + "）");
                Assert.That(resize.Capped, Is.False, (n + 1) + " 回目の直後");
            }

            Assert.That(resize.Observe(ChangedAt + 0.875f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "5 回目（時刻 10.875）");
            Assert.That(resize.Capped, Is.True, "5 回目の直後");
            Assert.That(resize.Observe(ChangedAt + 0.9375f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "6 回目（時刻 10.9375）");
            Assert.That(resize.Capped, Is.True, "6 回目の直後");
        }

        [Test]
        [Description("同じ時刻に続けて呼んだときも、4 回書き直した後の 5 回目以降の呼び出しの直後に、上限で止めたことを示す")]
        public void Capped_IsTrue_AfterFourRewritesAtTheSameTime()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            var first = ChangedAt + 0.5f;

            for (var n = 1; n <= 4; n++)
            {
                Assert.That(resize.Observe(first, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "時刻 " + first + " の " + n + " 回目");
                Assert.That(resize.Capped, Is.False, "時刻 " + first + " の " + n + " 回目の直後");
            }

            for (var n = 5; n <= 7; n++)
            {
                Assert.That(resize.Observe(first, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 " + first + " の " + n + " 回目");
                Assert.That(resize.Capped, Is.True, "時刻 " + first + " の " + n + " 回目の直後");
            }
        }

        [Test]
        [Description("一度も呼んでいない判定は、上限で止めたことを示さない")]
        public void Capped_IsFalse_BeforeAnyCall()
        {
            Assert.That(new ScaleChangeResize().Capped, Is.False);
        }

        [Test]
        [Description("書き直した呼び出し・大きさが size state のままの呼び出し・大きさが比と合わない呼び出し・期限切れの呼び出し・拡大率が変わっていない呼び出しの直後は、上限で止めたことを示さない")]
        public void Capped_IsFalse_AfterCallsRefusedOrAcceptedForOtherReasons()
        {
            // 書き直した呼び出し
            var rewritten = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(rewritten.Observe(ChangedAt + 0.5f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "書き直した呼び出し");
            Assert.That(rewritten.Capped, Is.False, "書き直した呼び出しの直後");

            // 大きさが size state のままの呼び出し（拡大率が変わった呼び出しを含む）
            var atState = Started(1.5f, BigWidth, BigHeight, 0f);
            Assert.That(atState.Capped, Is.False, "最初の呼び出しの直後");
            Assert.That(atState.Observe(ChangedAt, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "拡大率が変わり、大きさは size state のまま");
            Assert.That(atState.Capped, Is.False, "大きさが size state のままの呼び出しの直後");

            // 大きさが比と合わない呼び出し
            var mismatched = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(mismatched.Observe(ChangedAt + 0.5f, 1.25f, 3840f, 2160f, BigWidth, BigHeight), Is.False, "大きさ 3840x2160");
            Assert.That(mismatched.Capped, Is.False, "大きさが比と合わない呼び出しの直後");

            // 期限切れの呼び出し
            var expired = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(expired.Observe(ChangedAt + 2.5f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "変化から 2.5 秒");
            Assert.That(expired.Capped, Is.False, "期限切れの呼び出しの直後");

            // 拡大率が変わっていない呼び出し
            var unchanged = Started(1.5f, BigWidth, BigHeight, 0f);
            Assert.That(unchanged.Observe(0.5f, 1.5f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "拡大率 1.5 のまま / 大きさ 1706x1280");
            Assert.That(unchanged.Capped, Is.False, "拡大率が変わっていない呼び出しの直後");
        }

        [Test]
        [Description("拡大率・大きさ・size state のどれかが有限の正の値でない呼び出しの直後は、上限で止めたことを示さない")]
        public void Capped_IsFalse_AfterCallWithArgumentNotPositiveFinite()
        {
            for (var index = 0; index < ArgumentNames.Length; index++)
            {
                foreach (var bad in NotPositiveFinite)
                {
                    var fresh = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                    Assert.That(ObserveWithBad(fresh, ChangedAt + 0.5f, 1.25f, 1706f, 1280f, BigWidth, BigHeight, index, bad), Is.False, Bad(index, bad));
                    Assert.That(fresh.Capped, Is.False, Bad(index, bad) + " の直後");

                    // 上限で止めた直後でも、無効な呼び出しで偽に戻る
                    var capped = CappedAfterFourRewrites();
                    Assert.That(ObserveWithBad(capped, ChangedAt + 1.0625f, 1.25f, 1706f, 1280f, BigWidth, BigHeight, index, bad), Is.False, "上限で止めた後に " + Bad(index, bad));
                    Assert.That(capped.Capped, Is.False, "上限で止めた後の " + Bad(index, bad) + " の直後");

                    // 無効な呼び出しは書き直しの回数も変えないので、次の有効な呼び出しはまた上限で止まる
                    Assert.That(capped.Observe(ChangedAt + 1.125f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, Bad(index, bad) + " の後の有効な呼び出し");
                    Assert.That(capped.Capped, Is.True, Bad(index, bad) + " の後の有効な呼び出しの直後");
                }
            }
        }

        [Test]
        [Description("上限で止めた後でも、次の呼び出しが上限以外の理由で書き直さなければ、上限で止めたことを示さなくなる")]
        public void Capped_TurnsFalse_WhenNextCallIsRefusedForAnotherReason()
        {
            // 大きさが size state に戻った
            var backToState = CappedAfterFourRewrites();
            Assert.That(backToState.Observe(ChangedAt + 1.0625f, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "大きさが size state に戻った");
            Assert.That(backToState.Capped, Is.False, "大きさが size state に戻った呼び出しの直後");

            // 大きさが比と合わなくなった
            var mismatched = CappedAfterFourRewrites();
            Assert.That(mismatched.Observe(ChangedAt + 1.0625f, 1.25f, 3840f, 2160f, BigWidth, BigHeight), Is.False, "大きさ 3840x2160");
            Assert.That(mismatched.Capped, Is.False, "大きさが比と合わない呼び出しの直後");

            // 期限切れ。最後の書き直しから 1 秒たっておらず、期限が無ければ上限で止まる時刻
            var expired = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            var rewrites = new[] { ChangedAt + 1.5f, ChangedAt + 1.625f, ChangedAt + 1.75f, ChangedAt + 1.875f };
            foreach (var t in rewrites)
            {
                Assert.That(expired.Observe(t, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "時刻 " + t + " の書き直し");
            }

            Assert.That(expired.Observe(ChangedAt + 1.9375f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 11.9375（5 回目）");
            Assert.That(expired.Capped, Is.True, "時刻 11.9375 の直後");
            Assert.That(expired.Observe(ChangedAt + 2.0625f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 12.0625（変化から 2 秒を過ぎた）");
            Assert.That(expired.Capped, Is.False, "期限切れの呼び出しの直後");
        }

        [Test]
        [Description("上限で止めた後、1 秒たって書き直しが再開した呼び出しの直後は、上限で止めたことを示さない")]
        public void Capped_TurnsFalse_WhenRewritingResumesAfterOneSecond()
        {
            // 書き直しは時刻 10.5 / 10.625 / 10.75 / 10.875。11.5 で 10.5 の分が数から外れる
            var resize = CappedAfterFourRewrites();
            Assert.That(resize.Observe(ChangedAt + 1.4375f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "時刻 11.4375（10.5 から 1 秒たっていない）");
            Assert.That(resize.Capped, Is.True, "時刻 11.4375 の直後");

            Assert.That(resize.Observe(ChangedAt + 1.5f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "時刻 11.5（10.5 から 1 秒）");
            Assert.That(resize.Capped, Is.False, "書き直しが再開した呼び出しの直後");
        }

        // ---- 拡大率が続けて変わるとき ----

        [Test]
        [Description("拡大率が続けて変わったときは、最後の変化の比で判定する")]
        public void Observe_UsesTheLastScaleChange_WhenScaleChangesRepeatedly()
        {
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(resize.Observe(ChangedAt + 0.5f, 1f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "1.25 → 1.0（大きさは size state のまま）");
            Assert.That(resize.From, Is.EqualTo(1.25f), "From");
            Assert.That(resize.To, Is.EqualTo(1f), "To");

            Assert.That(resize.Observe(ChangedAt + 0.75f, 1f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "前の変化 1.5 → 1.25 の比の大きさ");
            Assert.That(resize.Observe(ChangedAt + 0.875f, 1f, 1365f, 1024f, BigWidth, BigHeight), Is.False, "最初の拡大率からの比 1.0 / 1.5 の大きさ");
            Assert.That(resize.Observe(ChangedAt + 1f, 1f, 1638f, 1229f, BigWidth, BigHeight), Is.True, "最後の変化 1.25 → 1.0 の比の大きさ（1638.4 x 1228.8）");
        }

        [Test]
        [Description("拡大率が行き来したときも、そのつど最後の変化の比で判定する")]
        public void Observe_UsesTheLastScaleChange_WhenScaleGoesBackAndForth()
        {
            var resize = Started(1.5f, BigWidth, BigHeight, 0f);

            Assert.That(resize.Observe(ChangedAt, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, "1.5 → 1.25");
            Assert.That(resize.Observe(ChangedAt + 0.5f, 1.25f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "書き直した大きさ");

            Assert.That(resize.Observe(ChangedAt + 1.5f, 1.5f, 2458f, 1843f, BigWidth, BigHeight), Is.True, "1.25 → 1.5");
            Assert.That(resize.From, Is.EqualTo(1.25f), "From");
            Assert.That(resize.To, Is.EqualTo(1.5f), "To");
            Assert.That(resize.Observe(ChangedAt + 1.75f, 1.5f, 1706f, 1280f, BigWidth, BigHeight), Is.False, "前の変化 1.5 → 1.25 の比の大きさ");
        }

        [Test]
        [Description("拡大率が続けて変わったときは、2 秒の期限を最後の変化から数える")]
        public void Observe_CountsPendingSecondsFromTheLastScaleChange()
        {
            // 1.5 → 1.25（時刻 10）→ 1.0（時刻 11.5）。最初の変化から 3 秒、最後の変化から 1.5 秒
            var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(resize.Observe(ChangedAt + 1.5f, 1f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "1.25 → 1.0");
            Assert.That(resize.Observe(ChangedAt + 3f, 1f, 1638f, 1229f, BigWidth, BigHeight), Is.True, "最後の変化から 1.5 秒");

            // 最後の変化から 2 秒を過ぎれば書き直さない
            var expired = Changed(1.5f, 1.25f, BigWidth, BigHeight);
            Assert.That(expired.Observe(ChangedAt + 1.5f, 1f, BigWidth, BigHeight, BigWidth, BigHeight), Is.False, "1.25 → 1.0");
            Assert.That(expired.Observe(ChangedAt + 3.75f, 1f, 1638f, 1229f, BigWidth, BigHeight), Is.False, "最後の変化から 2.25 秒");
        }

        // ---- 有限の正の値でない入力 ----

        [Test]
        [Description("拡大率・大きさ・size state のどれかが有限の正の値でないときは、ほかの条件を満たしていても書き直さない")]
        public void Observe_DoesNotRewrite_WhenAnyArgumentIsNotPositiveFinite()
        {
            for (var index = 0; index < ArgumentNames.Length; index++)
            {
                foreach (var bad in NotPositiveFinite)
                {
                    var resize = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                    Assert.That(
                        ObserveWithBad(resize, ChangedAt + 0.5f, 1.25f, 1706f, 1280f, BigWidth, BigHeight, index, bad),
                        Is.False,
                        Bad(index, bad));

                    // 同じ判定で、すべての引数が有効なら書き直す
                    Assert.That(resize.Observe(ChangedAt + 0.75f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, Bad(index, bad) + " の後の有効な呼び出し");
                }
            }
        }

        [Test]
        [Description("拡大率・大きさ・size state のどれかが有限の正の値でない呼び出しは、前回の拡大率も、覚えている拡大率の変化も変えない")]
        public void Observe_RemembersNothing_WhenAnyArgumentIsNotPositiveFinite()
        {
            for (var index = 0; index < ArgumentNames.Length; index++)
            {
                foreach (var bad in NotPositiveFinite)
                {
                    // 拡大率以外が無効なときは、無効な呼び出しの拡大率を前後の有効な呼び出しと違う値にする
                    foreach (var scaleInBadCall in new[] { 1f, 1.25f, 1.5f })
                    {
                        var where = Bad(index, bad) + (index == 0 ? string.Empty : " / 拡大率 " + scaleInBadCall);

                        // 1.5 →［無効］→ 1.25 は 1.5 → 1.25 として検出する
                        var between = Started(1.5f, BigWidth, BigHeight, 0f);
                        Assert.That(ObserveWithBad(between, 5f, scaleInBadCall, BigWidth, BigHeight, BigWidth, BigHeight, index, bad), Is.False, where);
                        Assert.That(between.From, Is.EqualTo(0f), where + ": 無効な呼び出しの後の From");
                        Assert.That(between.To, Is.EqualTo(0f), where + ": 無効な呼び出しの後の To");
                        Assert.That(between.Observe(ChangedAt, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, where + ": 1.5 →［無効］→ 1.25");
                        Assert.That(between.From, Is.EqualTo(1.5f), where + ": From");
                        Assert.That(between.To, Is.EqualTo(1.25f), where + ": To");

                        // 覚えている変化 1.5 → 1.25 は、無効な呼び出しで置き換わらない
                        var pending = Changed(1.5f, 1.25f, BigWidth, BigHeight);
                        Assert.That(ObserveWithBad(pending, ChangedAt + 0.5f, scaleInBadCall, 1706f, 1280f, BigWidth, BigHeight, index, bad), Is.False, where);
                        Assert.That(pending.From, Is.EqualTo(1.5f), where + ": 無効な呼び出しの後の From");
                        Assert.That(pending.To, Is.EqualTo(1.25f), where + ": 無効な呼び出しの後の To");
                        Assert.That(pending.Observe(ChangedAt + 1f, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.True, where + ": 変化 1.5 → 1.25 の後に［無効］");

                        // 最初の呼び出しが無効なら、次の有効な呼び出しが最初の呼び出しになる
                        var first = new ScaleChangeResize();
                        Assert.That(ObserveWithBad(first, 0f, 1.5f, BigWidth, BigHeight, BigWidth, BigHeight, index, bad), Is.False, where + ": 最初の呼び出し");
                        Assert.That(first.Observe(ChangedAt, 1.25f, 1706f, 1280f, BigWidth, BigHeight), Is.False, where + ": 最初の有効な呼び出し");
                        Assert.That(first.From, Is.EqualTo(0f), where + ": 最初の有効な呼び出しの後の From");
                        Assert.That(first.To, Is.EqualTo(0f), where + ": 最初の有効な呼び出しの後の To");
                        Assert.That(first.Observe(ChangedAt + 0.5f, 1f, 1638f, 1229f, BigWidth, BigHeight), Is.True, where + ": 1.25 → 1.0");

                        if (index == 0)
                        {
                            break;
                        }
                    }
                }
            }
        }

        // ---- 判定の不変条件 ----

        [Test]
        [Description("拡大率・size state・大きさ・遅れをどう組み合わせても、書き直すのは、直近 2 秒以内に拡大率が前 → 後に変わり、幅と高さがどちらも size state × 後/前 と 2px 以内で一致し、size state とは合っていないときに限る")]
        public void Observe_RewritesOnlyWhenRecentScaleChangeExplainsTheSize_ForEveryCombination()
        {
            // 比を掛けた値からのずれ。境界（ちょうど 2px）は割り切れる組み合わせで別に確かめ、ここでは境界から 0.5px 離す
            var offsets = new[] { -3f, -2.5f, -1.5f, -0.5f, 0f, 0.5f, 1.5f, 2.5f, 3f };
            var delays = new[] { 0f, 0.5f, 2f, 2.5f };

            var checkedCount = 0;
            var trueCount = 0;
            var falseCount = 0;

            foreach (var state in States)
            {
                var sw = state[0];
                var sh = state[1];
                foreach (var from in Scales)
                {
                    foreach (var to in Scales)
                    {
                        var tw = (double)sw * to / from;
                        var th = (double)sh * to / from;

                        var sizes = new List<float[]>();
                        foreach (var dw in offsets)
                        {
                            foreach (var dh in offsets)
                            {
                                sizes.Add(new[] { (float)(tw + dw), (float)(th + dh) });
                            }
                        }

                        sizes.Add(new[] { (float)Math.Floor(tw), (float)Math.Floor(th) });
                        sizes.Add(new[] { (float)Math.Ceiling(tw), (float)Math.Ceiling(th) });
                        sizes.Add(new[] { sw, sh });
                        sizes.Add(new[] { 3840f, 2160f });
                        sizes.Add(new[] { 2560f, 1440f });
                        sizes.Add(new[] { sw * 2f, sh * 2f });
                        sizes.Add(new[] { sw * 0.5f, sh * 0.5f });
                        sizes.Add(new[] { (float)((double)sw * from / to), (float)((double)sh * from / to) });

                        foreach (var size in sizes)
                        {
                            foreach (var delay in delays)
                            {
                                var resize = Changed(from, to, sw, sh);
                                var actual = resize.Observe(ChangedAt + delay, to, size[0], size[1], sw, sh);

                                var changed = from != to;
                                var recent = delay <= 2f;
                                var matchesRatio = Math.Abs(size[0] - tw) <= 2.0 && Math.Abs(size[1] - th) <= 2.0;
                                var matchesState = Math.Abs(size[0] - sw) <= 1f && Math.Abs(size[1] - sh) <= 1f;
                                var expected = changed && recent && matchesRatio && !matchesState;

                                if (actual != expected)
                                {
                                    Assert.Fail(
                                        from + " → " + to + " / size state " + Size(sw, sh) + " / 大きさ " + Size(size[0], size[1]) + " / 遅れ " + delay
                                        + " 秒: 期待 " + expected + "、実際 " + actual);
                                }

                                checkedCount++;
                                if (expected)
                                {
                                    trueCount++;
                                }
                                else
                                {
                                    falseCount++;
                                }
                            }
                        }
                    }
                }
            }

            // 総当たりの中に、書き直す組み合わせと書き直さない組み合わせの両方が含まれていること
            Assert.That(checkedCount, Is.EqualTo(States.Length * Scales.Length * Scales.Length * (offsets.Length * offsets.Length + 8) * delays.Length));
            Assert.That(trueCount, Is.GreaterThan(0), "書き直す組み合わせが無い");
            Assert.That(falseCount, Is.GreaterThan(0), "書き直さない組み合わせが無い");
        }
    }
}
