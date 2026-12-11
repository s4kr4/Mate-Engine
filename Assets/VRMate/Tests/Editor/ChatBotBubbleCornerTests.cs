using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）の会話の吹き出し（自分の発言・アバターの発言）と入力欄の、背景と枠線の角の半径を確かめる。
    /// ChatBot の公開フィールド bubbleCornerRadius（float、既定 16、吹き出しのローカル座標の px）が正のとき、背景の角はその半径で、
    /// 枠線の角は背景の角と同心になるよう bubbleCornerRadius + borderWidth の半径で描かれる。0 以下のときは、背景も枠線もスプライト本来の角で描かれる。
    /// 描かれる角の半径は、スプライトの枠の幅を Image の pixelsPerUnit × pixelsPerUnitMultiplier で割った値で、
    /// 枠の合計が部品の幅（高さ）を越える軸では Unity が部品の大きさに合わせて縮めた値である（ChatBotToolTagsLayoutTests と同じ計算）。
    /// スプライトは実機の Background_UI.png と同じ比率（9 分割の枠が四辺とも 30px、100 pixelsPerUnit）のものを使う。
    /// EditMode では Unity のメッセージは呼ばれないので、Initialize・AddBubble は反射で呼ぶ。
    /// asmdef から Assembly-CSharp は参照できないので、型とフィールドは名前で取る。場面は ChatBotBubbleBorderTests と同じ形の階層を作る。
    /// </summary>
    public class ChatBotBubbleCornerTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const string BorderName = "Border";

        private const string CornerRadiusField = "bubbleCornerRadius";

        private const float DefaultBubbleCornerRadius = 16f;

        private const float DefaultBorderWidth = 2f;

        // 既定（16）とも、スプライト本来の角（30）とも区別できる角の半径と枠線の太さ
        private const float CustomBubbleCornerRadius = 7.5f;
        private const float CustomBorderWidth = 1.5f;

        // 実機の背景のスプライト（Background_UI.png）の 9 分割の枠と pixelsPerUnit
        private const float SpriteBorder = 30f;
        private const float SpritePixelsPerUnit = 100f;

        // 実機の ChatBot の設定（吹き出しが角の半径の 2 倍より大きくなり、Unity が角を縮めない大きさ）
        private const int FontSize = 20;
        private const int BubbleWidth = 500;
        private const float TextPadding = 24f;

        private const float Tolerance = 1e-2f;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();

        [TearDown]
        public void DestroyCreatedObjects()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();

            for (var i = _assets.Count - 1; i >= 0; i--)
            {
                if (_assets[i] != null)
                {
                    Object.DestroyImmediate(_assets[i]);
                }
            }

            _assets.Clear();
        }

        // ---- 設定 ----

        /// <summary>ChatBot は公開フィールド bubbleCornerRadius（float、既定 16）を持つ。</summary>
        [Test]
        public void ChatBot_HasPublicBubbleCornerRadius_DefaultingTo16()
        {
            var scene = Arrange();

            var field = CornerField(scene);

            Assert.That((float)field.GetValue(scene.ChatBot), Is.EqualTo(DefaultBubbleCornerRadius).Within(Tolerance), "bubbleCornerRadius の既定");
        }

        // ---- 背景の角 ----

        /// <summary>
        /// 会話の吹き出し（自分の発言・アバターの発言）と入力欄の背景は、bubbleCornerRadius を変えなければ、角の半径が既定の 16 で描かれる。
        /// パネルが開いている間に作っても閉じている間に作っても同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Backgrounds_AreDrawnWithDefaultBubbleCornerRadius(bool madeWhileOpen)
        {
            var scene = Arrange();

            var targets = MakeTargets(scene, madeWhileOpen);

            foreach (var target in targets)
            {
                ExpectCornerRadius(BackgroundImage(target), DefaultBubbleCornerRadius, target.Name + " の背景");
            }
        }

        /// <summary>
        /// bubbleCornerRadius を 7.5 にすると、会話の吹き出し（自分の発言・アバターの発言）と入力欄の背景は、角の半径が 7.5 で描かれる。
        /// パネルが開いている間に作っても閉じている間に作っても同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Backgrounds_AreDrawnWithBubbleCornerRadius(bool madeWhileOpen)
        {
            var scene = Arrange();
            SetCornerRadius(scene, CustomBubbleCornerRadius);

            var targets = MakeTargets(scene, madeWhileOpen);

            foreach (var target in targets)
            {
                ExpectCornerRadius(BackgroundImage(target), CustomBubbleCornerRadius, target.Name + " の背景");
            }
        }

        // ---- 枠線の角 ----

        /// <summary>
        /// 会話の吹き出し（自分の発言・アバターの発言）と入力欄の枠線は、bubbleCornerRadius と borderWidth を変えなければ、
        /// 角の半径が 16 + 2 = 18 で描かれ、背景の角と同心になる。パネルが開いている間に作っても閉じている間に作っても同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Borders_AreDrawnWithBubbleCornerRadiusPlusDefaultBorderWidth(bool madeWhileOpen)
        {
            var scene = Arrange();

            var targets = MakeTargets(scene, madeWhileOpen);

            foreach (var target in targets)
            {
                ExpectCornerRadius(FindBorder(target), DefaultBubbleCornerRadius + DefaultBorderWidth, target.Name + " の枠線");
            }
        }

        /// <summary>
        /// bubbleCornerRadius を 7.5、borderWidth を 1.5 にすると、会話の吹き出し（自分の発言・アバターの発言）と入力欄の枠線は、
        /// 角の半径が 7.5 + 1.5 = 9 で描かれ、背景の角と同心になる。パネルが開いている間に作っても閉じている間に作っても同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Borders_AreDrawnWithBubbleCornerRadiusPlusBorderWidth(bool madeWhileOpen)
        {
            var scene = Arrange();
            SetCornerRadius(scene, CustomBubbleCornerRadius);
            SetField(scene.ChatBot, "borderWidth", CustomBorderWidth);

            var targets = MakeTargets(scene, madeWhileOpen);

            foreach (var target in targets)
            {
                ExpectCornerRadius(FindBorder(target), CustomBubbleCornerRadius + CustomBorderWidth, target.Name + " の枠線");
            }
        }

        // ---- 角の半径を指定しないとき ----

        /// <summary>
        /// bubbleCornerRadius が 0 以下（0・-5）のとき、会話の吹き出し（自分の発言・アバターの発言）と入力欄の背景と枠線は、
        /// pixelsPerUnitMultiplier が 1 のままで、スプライト本来の角（枠 30px を Canvas の単位に直した半径）で描かれる。
        /// </summary>
        [TestCase(0f)]
        [TestCase(-5f)]
        public void NonPositiveBubbleCornerRadius_KeepsSpriteCorners(float radius)
        {
            var scene = Arrange();
            SetCornerRadius(scene, radius);

            var targets = MakeTargets(scene, true);

            foreach (var target in targets)
            {
                var images = new[] { (BackgroundImage(target), target.Name + " の背景"), (FindBorder(target), target.Name + " の枠線") };
                foreach (var (image, name) in images)
                {
                    Assert.That(image.pixelsPerUnitMultiplier, Is.EqualTo(1f).Within(1e-6f), name + " の pixelsPerUnitMultiplier・" + DescribeImage(image));
                    Assert.That(image.canvas, Is.Not.Null, "ハーネス: " + name + " の Canvas が無い");
                    var expected = SpriteBorder * image.canvas.referencePixelsPerUnit / SpritePixelsPerUnit;
                    ExpectCornerRadius(image, expected, name);
                }
            }
        }

        // ---- ハーネス ----

        /// <summary>作った場面。Menu はチャット画面、ChatBot は Menu の子孫に置いた ChatBot、Sprite は吹き出しに使わせたスプライト。</summary>
        private sealed class Scene
        {
            public GameObject Menu;
            public Component ChatBot;
            public Sprite Sprite;
        }

        /// <summary>吹き出し・入力欄（Bubble のインスタンス）と、その文字（GetRectTransform）・背景（GetOuterRectTransform）。</summary>
        private sealed class BubbleParts
        {
            public string Name;
            public object Bubble;
            public RectTransform Text;
            public RectTransform Outer;
        }

        /// <summary>
        /// ChatBotBubbleBorderTests と同じ形の場面（ルートの Canvas の下の閉じたチャット画面の menu、その子の Chat（ChatBot）と Chat Bubbles）を作る。
        /// スプライトは roundedSprite16（cornerRadius の既定 16 で選ばれる）に与え、fontSize・bubbleWidth・textPadding は実機の値にする。
        /// AddBubble がコルーチンを始めないよう autoScrollOnNewMessage は false にする。背景マテリアルは与えない（角の形はマテリアルに依らない）。
        /// </summary>
        private Scene Arrange()
        {
            var root = NewObject("Canvas (test)");
            root.AddComponent<RectTransform>();
            var rootCanvas = root.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scene = new Scene();
            scene.Menu = NewChild("ChatMenuPanel (test)", root.transform);
            scene.Menu.SetActive(false);

            var chat = NewChild("Chat (test)", scene.Menu.transform);
            var bubbleContainer = NewChild("Chat Bubbles (test)", chat.transform);

            scene.ChatBot = chat.AddComponent(GameType("LLMUnitySamples.ChatBot"));
            SetField(scene.ChatBot, "chatContainer", bubbleContainer.transform);
            SetField(scene.ChatBot, "inputContainer", scene.Menu.transform);
            SetField(scene.ChatBot, "autoScrollOnNewMessage", false);
            SetField(scene.ChatBot, "fontSize", FontSize);
            SetField(scene.ChatBot, "bubbleWidth", BubbleWidth);
            SetField(scene.ChatBot, "textPadding", TextPadding);

            scene.Sprite = NewSprite();
            SetField(scene.ChatBot, "roundedSprite16", scene.Sprite);
            Assert.That((int)GetField(scene.ChatBot, "cornerRadius"), Is.LessThanOrEqualTo(16), "ハーネス: cornerRadius の既定で roundedSprite16 が選ばれない");
            Assert.That((float)GetField(scene.ChatBot, "borderWidth"), Is.EqualTo(DefaultBorderWidth).Within(Tolerance), "ハーネス: borderWidth の既定");

            Assert.That(rootCanvas.isRootCanvas, Is.True, "ハーネス: 場面のルートの Canvas がルートになっていない");
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");
            return scene;
        }

        /// <summary>実機の背景のスプライトと同じ比率（9 分割の枠が四辺とも 30px、100 pixelsPerUnit）のスプライト。テクスチャは実行時に作る。</summary>
        private Sprite NewSprite()
        {
            var texture = new Texture2D(128, 128);
            _assets.Add(texture);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 128, 128), new Vector2(0.5f, 0.5f), SpritePixelsPerUnit, 0, SpriteMeshType.FullRect,
                new Vector4(SpriteBorder, SpriteBorder, SpriteBorder, SpriteBorder));
            sprite.name = "Background_UI (test)";
            _assets.Add(sprite);
            Assert.That(sprite.border, Is.EqualTo(new Vector4(SpriteBorder, SpriteBorder, SpriteBorder, SpriteBorder)), "ハーネス: スプライトの枠");
            Assert.That(sprite.pixelsPerUnit, Is.EqualTo(SpritePixelsPerUnit).Within(Tolerance), "ハーネス: スプライトの pixelsPerUnit");
            return sprite;
        }

        private GameObject NewChild(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        /// <summary>
        /// パネルを madeWhileOpen のとおりにして Initialize を呼び、入力欄・自分の発言の吹き出し・アバターの発言の吹き出しを作る。
        /// 角の半径を測れるよう、そのあとパネルを開いて Canvas を更新する。
        /// </summary>
        private static List<BubbleParts> MakeTargets(Scene scene, bool madeWhileOpen)
        {
            scene.Menu.SetActive(madeWhileOpen);
            InvokeOn(scene.ChatBot, "Initialize");
            var targets = new List<BubbleParts>
            {
                InputBubbleOf(scene),
                AddBubble(scene, true),
                AddBubble(scene, false),
            };

            scene.Menu.SetActive(true);
            Canvas.ForceUpdateCanvases();

            foreach (var target in targets)
            {
                Assert.That(BackgroundImage(target).overrideSprite, Is.SameAs(scene.Sprite), "ハーネス: " + target.Name + " の背景が場面のスプライトを使っていない");
                Assert.That(BackgroundImage(target).type, Is.EqualTo(Image.Type.Sliced), "ハーネス: " + target.Name + " の背景が Sliced ではない");
            }

            return targets;
        }

        /// <summary>自分の発言（isPlayer）かアバターの発言の吹き出しを 1 つ足す（AddBubble を反射で呼ぶ）。</summary>
        private static BubbleParts AddBubble(Scene scene, bool isPlayer)
        {
            var bubble = InvokeOn(scene.ChatBot, "AddBubble", isPlayer ? "player message" : "ai message", isPlayer);
            Assert.That(bubble, Is.Not.Null, "ハーネス: AddBubble が吹き出しを返さない");
            return PartsOf(bubble, isPlayer ? "自分の発言の吹き出し" : "アバターの発言の吹き出し");
        }

        /// <summary>ChatBot の入力欄（inputBubble）。</summary>
        private static BubbleParts InputBubbleOf(Scene scene)
        {
            var input = GetField(scene.ChatBot, "inputBubble");
            Assert.That(input, Is.Not.Null, "ハーネス: Initialize の後も inputBubble が無い");
            return PartsOf(input, "入力欄");
        }

        private static BubbleParts PartsOf(object bubble, string name)
        {
            var parts = new BubbleParts
            {
                Name = name,
                Bubble = bubble,
                Text = (RectTransform)InvokeOn(bubble, "GetRectTransform"),
                Outer = (RectTransform)InvokeOn(bubble, "GetOuterRectTransform"),
            };
            Assert.That(parts.Text, Is.Not.Null, "ハーネス: " + name + " の文字の RectTransform が無い");
            Assert.That(parts.Outer, Is.Not.Null, "ハーネス: " + name + " の背景の RectTransform が無い");
            return parts;
        }

        /// <summary>背景（GetOuterRectTransform）の Image。</summary>
        private static Image BackgroundImage(BubbleParts target)
        {
            var image = target.Outer.GetComponent<Image>();
            Assert.That(image, Is.Not.Null, "ハーネス: " + target.Name + " の背景に Image が無い");
            return image;
        }

        /// <summary>吹き出しの文字の GameObject の子孫（非アクティブを含む）から、名前が "Border" の GameObject をちょうど 1 つ探し、その Image を返す。</summary>
        private static Image FindBorder(BubbleParts target)
        {
            var borders = target.Text.GetComponentsInChildren<Transform>(true).Where(t => t.name == BorderName).ToList();
            Assert.That(borders.Count, Is.EqualTo(1), "ハーネス: " + target.Name + " の枠線（" + BorderName + "）の数");
            var image = borders[0].GetComponent<Image>();
            Assert.That(image, Is.Not.Null, "ハーネス: " + target.Name + " の枠線（" + BorderName + "）に Image が無い");
            Assert.That(image.type, Is.EqualTo(Image.Type.Sliced), "ハーネス: " + target.Name + " の枠線が Sliced ではない");
            return image;
        }

        /// <summary>
        /// image の 8 つの角の半径（左下・右下・右上・左上の横と縦）が、どれも expected であることを確かめる。
        /// 部品の短辺が expected の 2 倍以上あり、Unity が角を縮めない大きさであることを先に確かめる。
        /// </summary>
        private static void ExpectCornerRadius(Image image, float expected, string name)
        {
            var size = image.rectTransform.rect.size;
            Assert.That(Mathf.Min(size.x, size.y), Is.GreaterThanOrEqualTo(2 * expected), "ハーネス: " + name + " の大きさ " + size + " が角の半径 " + expected + " の 2 倍より小さく、Unity が角を縮める");
            var corners = DrawnCornerRadii(image);
            var message = name + " の角の半径 " + DescribeCorners(corners) + "・期待 " + expected + "・" + DescribeImage(image);
            Assert.That(corners.Min(), Is.EqualTo(expected).Within(Tolerance), message);
            Assert.That(corners.Max(), Is.EqualTo(expected).Within(Tolerance), message);
        }

        /// <summary>
        /// Image が描く角の半径を、左下・右下・右上・左上の角の横と縦の 8 つで返す。
        /// スプライトの枠の幅を pixelsPerUnit × pixelsPerUnitMultiplier で割り、枠の合計が矩形の幅（高さ）を越える軸では、Unity と同じく矩形に合わせて縮める。
        /// </summary>
        private static float[] DrawnCornerRadii(Image image)
        {
            var sprite = image.overrideSprite;
            Assert.That(sprite, Is.Not.Null, "ハーネス: " + image.name + " にスプライトが無い");
            var unitsPerPixel = image.pixelsPerUnit * image.pixelsPerUnitMultiplier;
            Assert.That(unitsPerPixel, Is.GreaterThan(0f), "ハーネス: " + image.name + " の pixelsPerUnit × pixelsPerUnitMultiplier が 0");
            var border = sprite.border / unitsPerPixel;
            var size = image.rectTransform.rect.size;
            var horizontal = border.x + border.z;
            var vertical = border.y + border.w;
            var sx = horizontal > size.x && horizontal > 0f ? size.x / horizontal : 1f;
            var sy = vertical > size.y && vertical > 0f ? size.y / vertical : 1f;
            var left = border.x * sx;
            var right = border.z * sx;
            var bottom = border.y * sy;
            var top = border.w * sy;
            return new[] { left, bottom, right, bottom, right, top, left, top };
        }

        private static string DescribeCorners(float[] corners)
        {
            return "[" + string.Join(", ", corners.Select(c => c.ToString("0.###"))) + "]";
        }

        private static string DescribeImage(Image image)
        {
            var sprite = image.overrideSprite;
            return "type=" + image.type + " sprite=" + (sprite != null ? sprite.name + " border=" + sprite.border + " spritePPU=" + sprite.pixelsPerUnit : "null")
                + " pixelsPerUnit=" + image.pixelsPerUnit + " multiplier=" + image.pixelsPerUnitMultiplier
                + " referencePPU=" + (image.canvas != null ? image.canvas.referencePixelsPerUnit.ToString() : "null") + " rect=" + image.rectTransform.rect;
        }

        /// <summary>ChatBot の公開フィールド bubbleCornerRadius（float）。無い・公開でない・型が違うときは、その旨で失敗する。</summary>
        private static FieldInfo CornerField(Scene scene)
        {
            var field = scene.ChatBot.GetType().GetField(CornerRadiusField, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ChatBot に " + CornerRadiusField + " が無い");
            Assert.That(field.IsPublic, Is.True, "ChatBot の " + CornerRadiusField + " が公開フィールドではない");
            Assert.That(field.FieldType, Is.EqualTo(typeof(float)), "ChatBot の " + CornerRadiusField + " の型");
            return field;
        }

        private static void SetCornerRadius(Scene scene, float radius)
        {
            CornerField(scene).SetValue(scene.ChatBot, radius);
        }

        private static object GetField(Component target, string name)
        {
            var field = target.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: " + target.GetType().Name + " に " + name + " が無い");
            return field.GetValue(target);
        }

        private static void SetField(Component target, string name, object value)
        {
            var field = target.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: " + target.GetType().Name + " に " + name + " が無い");
            field.SetValue(target, value);
        }

        /// <summary>target の、引数の数が arguments と同じインスタンスメソッド name を呼ぶ。中で出た例外は、そのまま出す。</summary>
        private static object InvokeOn(object target, string name, params object[] arguments)
        {
            var methods = target.GetType().GetMethods(InstanceMembers)
                .Where(m => m.Name == name && m.GetParameters().Length == arguments.Length)
                .ToList();
            Assert.That(methods.Count, Is.EqualTo(1), "ハーネス: " + target.GetType().Name + " に引数 " + arguments.Length + " 個の " + name + " がちょうど 1 つ無い");
            try
            {
                return methods[0].Invoke(target, arguments);
            }
            catch (TargetInvocationException e)
            {
                throw e.InnerException ?? e;
            }
        }

        /// <summary>Assembly-CSharp（VRMate.WalkPlayer がある assembly）の型。</summary>
        private static Type GameType(string fullName)
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            var type = anchor.Assembly.GetType(fullName);
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }
    }
}
