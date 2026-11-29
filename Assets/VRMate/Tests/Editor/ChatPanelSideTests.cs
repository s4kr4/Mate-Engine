using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ChatPanelSide.Choose は、チャット画面を既定の側（アバターの左）と反対側（右）のどちらに出すかを、
    /// モニターの左右と、それぞれの側に出したときのチャット画面の左右（UniWindowController の座標の x）から決める。
    /// 既定の側がモニターに収まれば既定の側、そうでなく反対側が収まれば反対側、どちらも収まらなければモニターの中に見える幅が広い側（同じなら既定の側）。
    /// 端がモニターの端と等しいときは収まるとみなす。見える幅は、チャット画面とモニターが重なる幅で、重ならなければ 0。
    /// 入力のどれかが NaN・無限大のとき、またはモニター・チャット画面のどれかの幅（右 - 左）が負のときは、測れないものとして既定の側にする。
    /// </summary>
    public class ChatPanelSideTests
    {
        /// <summary>レイアウト 1 つのテストケース。名前は「テストの名前(label)」にする。</summary>
        private static TestCaseData Layout(string test, string label, float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight, ChatPanelSideKind expected)
        {
            return new TestCaseData(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight).Returns(expected).SetName(test + "(" + label + ")");
        }

        private static string Describe(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            return "モニター " + Show(monitorLeft) + "〜" + Show(monitorRight) + "・左 " + Show(defaultLeft) + "〜" + Show(defaultRight) + "・右 " + Show(oppositeLeft) + "〜" + Show(oppositeRight);
        }

        private static string Show(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        // ---- 既定の側（左）が収まる ----

        private static IEnumerable<TestCaseData> DefaultFits()
        {
            const string test = nameof(Choose_ReturnsDefault_WhenDefaultFits);
            yield return Layout(test, "左右とも収まる", 0f, 1920f, 500f, 800f, 1100f, 1400f, ChatPanelSideKind.Default);
            yield return Layout(test, "右は一部はみ出す", 0f, 1920f, 1300f, 1600f, 1700f, 2000f, ChatPanelSideKind.Default);
            yield return Layout(test, "右は全部はみ出す", 0f, 1920f, 1500f, 1800f, 2000f, 2300f, ChatPanelSideKind.Default);
            yield return Layout(test, "左端がモニターの左端ちょうど", 0f, 1920f, 0f, 300f, 400f, 700f, ChatPanelSideKind.Default);
            yield return Layout(test, "右端がモニターの右端ちょうど", 0f, 1920f, 1620f, 1920f, 2020f, 2320f, ChatPanelSideKind.Default);
            yield return Layout(test, "モニターと同じ幅でぴったり重なる", 0f, 300f, 0f, 300f, 400f, 700f, ChatPanelSideKind.Default);
            yield return Layout(test, "左のモニター（負の座標）", -1920f, 0f, -1500f, -1200f, -1000f, -700f, ChatPanelSideKind.Default);
            yield return Layout(test, "左のモニターで右端が 0 ちょうど", -1920f, 0f, -300f, 0f, 100f, 400f, ChatPanelSideKind.Default);
            yield return Layout(test, "小数の座標で左端がモニターの左端ちょうど", 10.25f, 1930.25f, 10.25f, 310.5f, 1700.75f, 2000.75f, ChatPanelSideKind.Default);
            yield return Layout(test, "幅 0", 0f, 1920f, 500f, 500f, 2000f, 2300f, ChatPanelSideKind.Default);
        }

        /// <summary>既定の側（左）がモニターに収まるとき、反対側が収まるかどうかに関わらず、既定の側に出す（端がモニターの端と等しいとき・負の座標・幅 0 を含む）。</summary>
        [TestCaseSource(nameof(DefaultFits))]
        public ChatPanelSideKind Choose_ReturnsDefault_WhenDefaultFits(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            return ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);
        }

        // ---- 既定の側が収まらず、反対側（右）が収まる ----

        private static IEnumerable<TestCaseData> OnlyOppositeFits()
        {
            const string test = nameof(Choose_ReturnsOpposite_WhenOnlyOppositeFits);
            yield return Layout(test, "左が左に一部はみ出す", 0f, 1920f, -100f, 200f, 600f, 900f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "左が左に全部はみ出す", 0f, 1920f, -500f, -200f, 300f, 600f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "左が左にわずかにはみ出す", 0f, 1920f, -0.25f, 299.75f, 600f, 900f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "左が右にはみ出す", 0f, 1920f, 1800f, 2100f, 1000f, 1300f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "右の右端がモニターの右端ちょうど", 0f, 1920f, -100f, 200f, 1620f, 1920f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "右の左端がモニターの左端ちょうど", 0f, 1920f, 1800f, 2100f, 0f, 300f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "左のモニター（負の座標）で左にはみ出す", -1920f, 0f, -2000f, -1700f, -1300f, -1000f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "右のモニターで、左が左のモニターにはみ出す", 1920f, 3840f, 1800f, 2100f, 2500f, 2800f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "右の幅が 0", 0f, 1920f, -200f, 100f, 600f, 600f, ChatPanelSideKind.Opposite);
        }

        /// <summary>既定の側（左）がモニターに収まらず、反対側（右）が収まるとき、反対側に出す（わずかなはみ出し・端がモニターの端と等しいとき・負の座標を含む）。</summary>
        [TestCaseSource(nameof(OnlyOppositeFits))]
        public ChatPanelSideKind Choose_ReturnsOpposite_WhenOnlyOppositeFits(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            return ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);
        }

        // ---- どちらも収まらない ----

        private static IEnumerable<TestCaseData> NeitherFitsWithDifferentVisibleWidths()
        {
            const string test = nameof(Choose_ReturnsWiderVisibleSide_WhenNeitherFits);
            yield return Layout(test, "右のほうが広く見える（100 と 200）", 0f, 1920f, -200f, 100f, 1720f, 2020f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "左のほうが広く見える（250 と 50）", 0f, 1920f, -50f, 250f, 1870f, 2170f, ChatPanelSideKind.Default);
            yield return Layout(test, "左は全部はみ出し、右は 10 だけ見える", 0f, 1920f, -400f, -100f, 1910f, 2210f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "右は全部はみ出し、左は 10 だけ見える", 0f, 1920f, -290f, 10f, 2000f, 2300f, ChatPanelSideKind.Default);
            yield return Layout(test, "見える幅の差が 0.25", 0f, 1920f, -100.5f, 199.5f, 1720.25f, 2020.25f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "モニターより広く、右のほうが広く見える（600 と 800）", 0f, 1000f, -800f, 600f, 200f, 1600f, ChatPanelSideKind.Opposite);
            yield return Layout(test, "モニターより広く、左はモニター全体を覆う（1000 と 500）", 0f, 1000f, -100f, 1300f, 500f, 1900f, ChatPanelSideKind.Default);
            yield return Layout(test, "幅が違い、はみ出す量は左が多いが、見える幅も左が広い（400 と 220）", 0f, 1920f, -100f, 400f, 1700f, 1950f, ChatPanelSideKind.Default);
            yield return Layout(test, "左のモニター（負の座標）で右のほうが広く見える（120 と 150）", -1920f, 0f, -2100f, -1800f, -150f, 150f, ChatPanelSideKind.Opposite);
        }

        /// <summary>どちらの側もモニターに収まらないとき、モニターの中に見える幅が広い側に出す（モニターより広いとき・幅が違うとき・負の座標を含む）。</summary>
        [TestCaseSource(nameof(NeitherFitsWithDifferentVisibleWidths))]
        public ChatPanelSideKind Choose_ReturnsWiderVisibleSide_WhenNeitherFits(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            return ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);
        }

        private static IEnumerable<TestCaseData> NeitherFitsWithEqualVisibleWidths()
        {
            const string test = nameof(Choose_ReturnsDefault_WhenNeitherFitsAndVisibleWidthsAreEqual);
            yield return Layout(test, "同じ 150 だけ見える", 0f, 1920f, -150f, 150f, 1770f, 2070f, ChatPanelSideKind.Default);
            yield return Layout(test, "両側とも全部はみ出す", 0f, 1920f, -400f, -100f, 2000f, 2300f, ChatPanelSideKind.Default);
            yield return Layout(test, "両側とも全部はみ出し、右のほうがモニターに近い", 0f, 1920f, -1000f, -700f, 2000f, 2300f, ChatPanelSideKind.Default);
            yield return Layout(test, "両側ともモニターより広く、モニター全体を覆う", 0f, 1000f, -300f, 1100f, -100f, 1500f, ChatPanelSideKind.Default);
            yield return Layout(test, "モニターの幅が 0", 500f, 500f, 300f, 600f, 400f, 700f, ChatPanelSideKind.Default);
        }

        /// <summary>どちらの側もモニターに収まらず、見える幅が同じとき（両側とも全く見えないときを含む）、既定の側（左）に出す。</summary>
        [TestCaseSource(nameof(NeitherFitsWithEqualVisibleWidths))]
        public ChatPanelSideKind Choose_ReturnsDefault_WhenNeitherFitsAndVisibleWidthsAreEqual(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            return ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);
        }

        // ---- 測れない入力 ----

        // 測れる値のままなら反対側（右）に出るレイアウト。測れない値はこの 1 つを差し替えて作るので、既定の側に出れば差し替えが効いている
        private static readonly float[] MeasurableLayout = { 0f, 1920f, -200f, 100f, 600f, 900f };

        private static readonly string[] InputNames = { "モニターの左端", "モニターの右端", "左の左端", "左の右端", "右の左端", "右の右端" };

        /// <summary>測れない入力の基準にするレイアウト（左が左にはみ出し、右が収まる）では、反対側（右）に出す。</summary>
        [Test]
        public void Choose_ReturnsOpposite_ForMeasurableBaseLayout()
        {
            var v = MeasurableLayout;

            var side = ChatPanelSide.Choose(v[0], v[1], v[2], v[3], v[4], v[5]);

            Assert.That(side, Is.EqualTo(ChatPanelSideKind.Opposite), Describe(v[0], v[1], v[2], v[3], v[4], v[5]));
        }

        private static IEnumerable<TestCaseData> NotFiniteInputs()
        {
            var values = new Dictionary<string, float>
            {
                { "NaN", float.NaN },
                { "+∞", float.PositiveInfinity },
                { "-∞", float.NegativeInfinity },
            };
            for (var index = 0; index < MeasurableLayout.Length; index++)
            {
                foreach (var value in values)
                {
                    var layout = (float[])MeasurableLayout.Clone();
                    layout[index] = value.Value;
                    yield return new TestCaseData(layout[0], layout[1], layout[2], layout[3], layout[4], layout[5])
                        .SetName(nameof(Choose_ReturnsDefault_WhenAnyInputIsNotFinite) + "(" + InputNames[index] + "が " + value.Key + ")");
                }
            }
        }

        /// <summary>入力のどれか 1 つが NaN・+∞・-∞ のとき、測れる値のままなら反対側に出るレイアウトでも、既定の側（左）に出す。</summary>
        [TestCaseSource(nameof(NotFiniteInputs))]
        public void Choose_ReturnsDefault_WhenAnyInputIsNotFinite(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            var side = ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);

            Assert.That(side, Is.EqualTo(ChatPanelSideKind.Default), Describe(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight));
        }

        private static IEnumerable<TestCaseData> NegativeWidths()
        {
            const string test = nameof(Choose_ReturnsDefault_WhenAnyWidthIsNegative);
            yield return Layout(test, "左の幅が負", 0f, 1920f, -50f, -300f, 600f, 900f, ChatPanelSideKind.Default);
            yield return Layout(test, "右の幅が負", 0f, 1920f, -200f, 100f, 900f, 600f, ChatPanelSideKind.Default);
            yield return Layout(test, "右の幅がわずかに負（-0.25）", 0f, 1920f, -200f, 100f, 900f, 899.75f, ChatPanelSideKind.Default);
            yield return Layout(test, "モニターの幅が負", 1920f, 0f, -200f, 100f, 600f, 900f, ChatPanelSideKind.Default);
            yield return Layout(test, "モニターと右の幅が負で、右がモニターに入る向き", 1000f, 0f, -200f, 100f, 1200f, -100f, ChatPanelSideKind.Default);
            yield return Layout(test, "左のモニター（負の座標）で右の幅が負", -1920f, 0f, -2000f, -1700f, -1000f, -1300f, ChatPanelSideKind.Default);
        }

        /// <summary>モニター・既定の側・反対側のどれかの幅（右 - 左）が負のとき、測れる値なら反対側に出るレイアウトでも、既定の側（左）に出す。</summary>
        [TestCaseSource(nameof(NegativeWidths))]
        public ChatPanelSideKind Choose_ReturnsDefault_WhenAnyWidthIsNegative(float monitorLeft, float monitorRight, float defaultLeft, float defaultRight, float oppositeLeft, float oppositeRight)
        {
            return ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);
        }
    }
}
