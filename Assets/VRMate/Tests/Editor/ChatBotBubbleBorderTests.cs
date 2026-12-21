using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）の会話の吹き出しと入力欄に付く枠線を確かめる。
    /// ChatBot の公開フィールド borderColor（Color、既定 (201, 210, 230, 255)）と borderWidth（float、既定 2、吹き出しのローカル座標の px）で、
    /// 吹き出し・入力欄ごとに、背景の矩形を四辺それぞれ borderWidth だけ外へ広げた矩形の、"Border" という名前の GameObject の Image が 1 つ作られる。
    /// 枠線は背景と同じスプライトを Sliced で使い、色は borderColor（会話の吹き出しでは、背景マテリアルと同じシェーダーのマテリアルの _MainColor、入力欄では Image.color）。
    /// 枠線は背景と文字より後ろに描かれる。Bubble.GetSize と GetOuterRectTransform（背景）は枠線を付けても変わらない。
    /// 枠線は、吹き出しの文字の GameObject（GetRectTransform の GameObject。Bubble.Destroy が消すもの）の子孫から名前で探す。それより下の親子関係は問わない。
    /// 描画順は、同じ Canvas の中なら階層の順（前順の走査で先のものが後ろ）、別の Canvas なら Canvas.ForceUpdateCanvases の後の renderOrder（小さいものが後ろ）で比べる。
    /// EditMode では Unity のメッセージは呼ばれず Object.Destroy も使えないので、Initialize・AddBubble・EnsureSortingOrder は反射で呼び、
    /// 吹き出しを消すことは、Bubble.Destroy が消す文字の GameObject を DestroyImmediate することで表す。
    /// asmdef から Assembly-CSharp は参照できないので、型とフィールドは名前で取る。場面は ChatBotBubbleSortingTests と同じ形の階層を作る。
    /// </summary>
    public class ChatBotBubbleBorderTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const string BorderName = "Border";

        private const string BubbleShaderPath = "Assets/MATE ENGINE - Shaders/FadeByScreenOrWorld.shader";

        private const string MainColor = "_MainColor";

        private const float DefaultBorderWidth = 2f;

        private static readonly Color DefaultBorderColor = new Color32(201, 210, 230, 255);

        // 既定と区別できる枠線の色と太さ（透明度も既定と変える）
        private static readonly Color CustomBorderColor = new Color(0.25f, 0.5f, 0.75f, 0.6f);
        private const float CustomBorderWidth = 1.5f;

        // 背景マテリアルの _MainColor（自分の発言・アバターの発言で変え、枠線の色とも変える）
        private static readonly Color PlayerMainColor = new Color(0.9f, 0.1f, 0.2f, 1f);
        private static readonly Color AiMainColor = new Color(0.1f, 0.8f, 0.3f, 1f);

        // ChatBot の既定（10）と区別できる文字の余白
        private const float TextPadding = 7f;

        private const float Tolerance = 1e-3f;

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

        /// <summary>ChatBot は公開フィールド borderColor（Color、既定 (201, 210, 230, 255)）と borderWidth（float、既定 2）を持つ。</summary>
        [Test]
        public void ChatBot_HasPublicBorderColorAndWidth_WithDefaults()
        {
            var scene = Arrange();

            var color = BorderField(scene, "borderColor", typeof(Color));
            var width = BorderField(scene, "borderWidth", typeof(float));

            ExpectColor((Color)color.GetValue(scene.ChatBot), DefaultBorderColor, "borderColor の既定");
            Assert.That((float)width.GetValue(scene.ChatBot), Is.EqualTo(DefaultBorderWidth).Within(Tolerance), "borderWidth の既定");
        }

        [TestCase(true, 100f)]
        [TestCase(false, 100f)]
        [TestCase(true, 35f)]
        [TestCase(false, 35f)]
        public void TransparentMessages_ApplyToInputBackground(bool isPlayer, float percent)
        {
            var scene = Arrange();
            SetField(scene.ChatBot, "messageTransparency", percent);
            Initialize(scene);

            var bubble = AddBubble(scene, isPlayer);
            Assert.That(BackgroundImage(bubble).color.a, Is.EqualTo(1f - percent / 100f).Within(0.001f));
            Assert.That(FindBorder(bubble).enabled, Is.True);
            var input = InputBubbleOf(scene);
            Assert.That(BackgroundImage(input).color.a, Is.EqualTo(1f - percent / 100f).Within(0.001f));
            Assert.That(FindBorder(input), Is.Not.Null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ChangingTransparency_UpdatesExistingMessages(bool isPlayer)
        {
            var scene = Arrange();
            Initialize(scene);
            var bubble = AddBubble(scene, isPlayer);
            foreach (float percent in new[] { 100f, 20f, 0f })
            {
                SetField(scene.ChatBot, "messageTransparency", percent);
                InvokeOn(scene.ChatBot, "LateUpdate");
                Assert.That(BackgroundImage(bubble).color.a, Is.EqualTo(1f - percent / 100f).Within(0.001f));
                Assert.That(FindBorder(bubble).enabled, Is.True);
                var input = InputBubbleOf(scene);
                Assert.That(BackgroundImage(input).color.a, Is.EqualTo(1f - percent / 100f).Within(0.001f));
                Assert.That(FindBorder(input).enabled, Is.True);
            }
        }

        [Test]
        public void PreviewMessages_AddsOnePairOnlyToEmptyChat()
        {
            var scene = Arrange();
            Initialize(scene);
            InvokeOn(scene.ChatBot, "PreviewMessages");
            InvokeOn(scene.ChatBot, "PreviewMessages");
            var messages = (System.Collections.IList)GetField(scene.ChatBot, "chatBubbles");
            Assert.That(messages.Count, Is.EqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TransparentBubble_BorderLeavesCenterEmpty(bool input)
        {
            var scene = Arrange();
            SetField(scene.ChatBot, "messageTransparency", 100f);
            Initialize(scene);
            var border = FindBorder(input ? InputBubbleOf(scene) : AddBubble(scene, true));
            border.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 300f);
            border.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 100f);
            using var mesh = new VertexHelper();
            border.GetType().GetMethod("OnPopulateMesh", InstanceMembers, null,
                new[] { typeof(VertexHelper) }, null).Invoke(border, new object[] { mesh });
            var vertices = new System.Collections.Generic.List<UIVertex>();
            mesh.GetUIVertexStream(vertices);
            Assert.That(vertices.Count, Is.GreaterThan(0));
            for (int i = 0; i < vertices.Count; i += 3)
            {
                var bounds = new Bounds(vertices[i].position, Vector3.zero);
                bounds.Encapsulate(vertices[i + 1].position);
                bounds.Encapsulate(vertices[i + 2].position);
                Assert.That(bounds.Contains(border.rectTransform.rect.center), Is.False);
            }
        }

        [Test]
        public void InputCaret_CanBeMissingWhilePanelOpens()
        {
            var scene = Arrange();
            Initialize(scene);
            scene.Menu.SetActive(false);
            Assert.DoesNotThrow(() => InvokeOn(InputBubbleOf(scene).Bubble, "FixCaretSorting"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BackgroundAndBorder_HaveMatchingStraightChamfers(bool input)
        {
            var scene = Arrange();
            Initialize(scene);
            var bubble = input ? InputBubbleOf(scene) : AddBubble(scene, false);
            var background = BackgroundImage(bubble);
            var border = FindBorder(bubble);
            background.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 300f);
            background.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 100f);
            border.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 304f);
            border.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 104f);
            using var fill = new VertexHelper();
            using var frame = new VertexHelper();
            foreach (var image in new[] { background, border })
                image.GetType().GetMethod("OnPopulateMesh", InstanceMembers, null,
                    new[] { typeof(VertexHelper) }, null).Invoke(image, new object[] { image == border ? frame : fill });
            Assert.That(fill.currentVertCount, Is.EqualTo(8));
            Assert.That(frame.currentVertCount, Is.EqualTo(16));
            var vertex = UIVertex.simpleVert;
            for (int i = 0; i < 8; i++)
            {
                fill.PopulateUIVertex(ref vertex, i);
                Vector2 point = vertex.position;
                var delta = background.rectTransform.rect.size / 2f - new Vector2(Mathf.Abs(point.x), Mathf.Abs(point.y));
                Assert.That(delta.x + delta.y, Is.EqualTo(16f).Within(0.001f));
                Assert.That(Mathf.Min(delta.x, delta.y), Is.Zero.Within(0.001f));
                frame.PopulateUIVertex(ref vertex, 2 * i + 1);
                Assert.That(Vector2.Distance(point, vertex.position), Is.LessThan(0.001f));
            }
        }

        // ---- 枠線の形 ----

        /// <summary>
        /// 会話の吹き出し（自分の発言・アバターの発言）を追加すると、背景の矩形を四辺それぞれ borderWidth（既定の 2）だけ外へ広げた矩形の枠線用 Image が 1 つ作られ、
        /// 文字の大きさが変わって背景が伸び縮みしても、その関係を保つ。パネルが開いていても閉じていても同じ。
        /// </summary>
        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void Bubble_HasOneBorder_ExpandingBackgroundByDefaultWidth(bool isPlayer, bool madeWhileOpen)
        {
            var scene = Arrange();
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);

            var bubble = AddBubble(scene, isPlayer);

            ExpectBorderGeometry(bubble, DefaultBorderWidth);
        }

        /// <summary>borderWidth を 1.5 にすると、会話の吹き出し（自分の発言・アバターの発言）の枠線用 Image は、背景の矩形を四辺それぞれ 1.5 だけ外へ広げた矩形になる。パネルが開いていても閉じていても同じ。</summary>
        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void Bubble_HasOneBorder_ExpandingBackgroundByBorderWidth(bool isPlayer, bool madeWhileOpen)
        {
            var scene = Arrange();
            SetBorderWidth(scene, CustomBorderWidth);
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);

            var bubble = AddBubble(scene, isPlayer);

            ExpectBorderGeometry(bubble, CustomBorderWidth);
        }

        /// <summary>入力欄にも、背景の矩形を四辺それぞれ borderWidth（既定の 2）だけ外へ広げた矩形の枠線用 Image が 1 つ作られ、文字の大きさが変わってもその関係を保つ。パネルが開いていても閉じていても同じ。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void InputBubble_HasOneBorder_ExpandingBackgroundByDefaultWidth(bool madeWhileOpen)
        {
            var scene = Arrange();
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);

            ExpectBorderGeometry(InputBubbleOf(scene), DefaultBorderWidth);
        }

        /// <summary>borderWidth を 1.5 にすると、入力欄の枠線用 Image は、背景の矩形を四辺それぞれ 1.5 だけ外へ広げた矩形になる。パネルが開いていても閉じていても同じ。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void InputBubble_HasOneBorder_ExpandingBackgroundByBorderWidth(bool madeWhileOpen)
        {
            var scene = Arrange();
            SetBorderWidth(scene, CustomBorderWidth);
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);

            ExpectBorderGeometry(InputBubbleOf(scene), CustomBorderWidth);
        }

        /// <summary>会話の吹き出し（自分の発言・アバターの発言）と入力欄の枠線用 Image は、背景と同じスプライトを Sliced で使う。</summary>
        [Test]
        public void Borders_UseBackgroundSprite_Sliced()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            var targets = new List<BubbleParts>
            {
                InputBubbleOf(scene),
                AddBubble(scene, true),
                AddBubble(scene, false),
            };

            foreach (var target in targets)
            {
                var background = BackgroundImage(target);
                Assert.That(background.sprite, Is.SameAs(scene.Sprite), "ハーネス: " + target.Name + " の背景が場面のスプライトを使っていない");

                var border = FindBorder(target);
                Assert.That(border.sprite, Is.SameAs(background.sprite), target.Name + " の枠線のスプライトが背景と違う");
                Assert.That(border.type, Is.EqualTo(Image.Type.Sliced), target.Name + " の枠線の Image.type");
            }
        }

        // ---- 枠線の色 ----

        /// <summary>
        /// 会話の吹き出し（自分の発言・アバターの発言）の枠線用 Image のマテリアルは、その吹き出しの背景マテリアルと同じシェーダーで、_MainColor が borderColor（既定 (201, 210, 230, 255)）になり、
        /// 背景マテリアルの _MainColor は変わらない。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void BubbleBorder_UsesBackgroundShader_WithDefaultBorderColor(bool isPlayer)
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);

            var bubble = AddBubble(scene, isPlayer);

            ExpectBubbleBorderMaterial(scene, bubble, isPlayer, DefaultBorderColor);
        }

        /// <summary>borderColor を変えると、会話の吹き出し（自分の発言・アバターの発言）の枠線用マテリアルの _MainColor はその色（透明度を含む）になり、背景マテリアルの _MainColor は変わらない。パネルが開いていても閉じていても同じ。</summary>
        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void BubbleBorder_UsesBackgroundShader_WithBorderColor(bool isPlayer, bool madeWhileOpen)
        {
            var scene = Arrange();
            SetBorderColor(scene, CustomBorderColor);
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);

            var bubble = AddBubble(scene, isPlayer);

            ExpectBubbleBorderMaterial(scene, bubble, isPlayer, CustomBorderColor);
        }

        /// <summary>入力欄の枠線用 Image の color は borderColor（既定 (201, 210, 230, 255)）になる。</summary>
        [Test]
        public void InputBorder_ColorIsDefaultBorderColor()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);

            ExpectColor(FindBorder(InputBubbleOf(scene)).color, DefaultBorderColor, "入力欄の枠線の Image.color");
        }

        /// <summary>borderColor を変えると、入力欄の枠線用 Image の color はその色（透明度を含む）になる。パネルが開いていても閉じていても同じ。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void InputBorder_ColorIsBorderColor(bool madeWhileOpen)
        {
            var scene = Arrange();
            SetBorderColor(scene, CustomBorderColor);
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);

            ExpectColor(FindBorder(InputBubbleOf(scene)).color, CustomBorderColor, "入力欄の枠線の Image.color");
        }

        // ---- 描画順 ----

        /// <summary>パネルが開いている間に作った入力欄と会話の吹き出し（自分の発言・アバターの発言）の枠線は、背景より後ろ、かつ文字より後ろに描かれる。</summary>
        [Test]
        public void Borders_MadeWhileOpen_DrawBehindBackgroundAndText()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            var targets = new List<BubbleParts>
            {
                InputBubbleOf(scene),
                AddBubble(scene, true),
                AddBubble(scene, false),
            };

            Canvas.ForceUpdateCanvases();

            foreach (var target in targets)
            {
                ExpectBorderBehind(target, "開いている間に作った");
            }
        }

        /// <summary>
        /// パネルが閉じている間に作った入力欄と会話の吹き出し（自分の発言・アバターの発言）の枠線も、パネルを開いて EnsureSortingOrder() を呼んだ後は、背景より後ろ、かつ文字より後ろに描かれる。
        /// EnsureSortingOrder() を繰り返し呼んでも、枠線は 1 つのまま。
        /// </summary>
        [Test]
        public void Borders_MadeWhileClosed_DrawBehindBackgroundAndText_AfterEnsureSortingOrder()
        {
            var scene = Arrange();
            Initialize(scene);
            var targets = new List<BubbleParts>
            {
                InputBubbleOf(scene),
                AddBubble(scene, true),
                AddBubble(scene, false),
            };

            scene.Menu.SetActive(true);
            for (var round = 0; round < 3; round++)
            {
                foreach (var target in targets)
                {
                    InvokeOn(target.Bubble, "EnsureSortingOrder");
                }
            }

            Canvas.ForceUpdateCanvases();

            foreach (var target in targets)
            {
                ExpectBorderBehind(target, "閉じている間に作った");
            }
        }

        // ---- 吹き出しの大きさと当たり判定 ----

        /// <summary>
        /// 枠線を付けても、Bubble.GetSize() は文字の sizeDelta に四辺の余白（textPadding）を足した大きさのまま、
        /// GetOuterRectTransform() は背景（吹き出しの色・マテリアル・スプライトの Image を持ち、文字の矩形を余白だけ広げた矩形）の RectTransform のまま。
        /// 会話の吹き出し（自分の発言・アバターの発言）と入力欄の両方で確かめる。
        /// </summary>
        [Test]
        public void GetSizeAndOuterRect_StayOnBackground()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            var targets = new List<BubbleParts>
            {
                InputBubbleOf(scene),
                AddBubble(scene, true),
                AddBubble(scene, false),
            };

            foreach (var target in targets)
            {
                var text = target.Text;
                var size = (Vector2)InvokeOn(target.Bubble, "GetSize");
                var expectedSize = text.sizeDelta + new Vector2(2 * TextPadding, 2 * TextPadding);
                Assert.That(size.x, Is.EqualTo(expectedSize.x).Within(Tolerance), target.Name + " の GetSize().x");
                Assert.That(size.y, Is.EqualTo(expectedSize.y).Within(Tolerance), target.Name + " の GetSize().y");

                var outer = target.Outer;
                Assert.That(outer.name, Is.Not.EqualTo(BorderName), target.Name + " の GetOuterRectTransform が枠線を返している");
                var image = outer.GetComponent<Image>();
                Assert.That(image, Is.Not.Null, target.Name + " の GetOuterRectTransform に Image が無い");
                Assert.That(image.sprite, Is.SameAs(scene.Sprite), target.Name + " の GetOuterRectTransform の Image のスプライト");
                ExpectColor(image.color, target.BubbleColor, target.Name + " の GetOuterRectTransform の Image.color");
                if (target.Material != null)
                {
                    Assert.That(image.material, Is.SameAs(target.Material), target.Name + " の GetOuterRectTransform の Image のマテリアル");
                }

                ExpectRect(RectIn(outer, text), Expand(RectIn(text, text), TextPadding), target.Name + " の GetOuterRectTransform の矩形（文字の矩形を余白だけ広げたもの）");
            }
        }

        // ---- 吹き出しを消したとき ----

        /// <summary>会話の吹き出し（自分の発言・アバターの発言）を消すと（Bubble.Destroy が消す文字の GameObject を消すと）、その吹き出しの枠線の GameObject も一緒に消え、他の吹き出しの枠線は残る。</summary>
        [Test]
        public void DestroyingBubble_RemovesItsBorder()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            var player = AddBubble(scene, true);
            var ai = AddBubble(scene, false);
            var playerBorder = FindBorder(player).gameObject;
            var aiBorder = FindBorder(ai).gameObject;

            Object.DestroyImmediate(player.Text.gameObject);

            Assert.That(playerBorder == null, Is.True, "消した自分の発言の吹き出しの枠線が残っている");
            Assert.That(aiBorder == null, Is.False, "消していないアバターの発言の吹き出しの枠線まで消えた");
        }

        // ---- ハーネス ----

        /// <summary>作った場面。Menu はチャット画面、ChatBot は Menu の子孫に置いた ChatBot、Sprite は吹き出しに使わせたスプライト。</summary>
        private sealed class Scene
        {
            public GameObject Menu;
            public Component ChatBot;
            public Sprite Sprite;
            public Material PlayerMaterial;
            public Material AiMaterial;
            public Color PlayerColor;
            public Color AiColor;
        }

        /// <summary>吹き出し・入力欄（Bubble のインスタンス）と、その文字（GetRectTransform）・背景（GetOuterRectTransform）。</summary>
        private sealed class BubbleParts
        {
            public string Name;
            public object Bubble;
            public RectTransform Text;
            public RectTransform Outer;
            public Color BubbleColor;
            public Material Material;
        }

        /// <summary>
        /// ChatBotBubbleSortingTests と同じ形の場面（ルートの Canvas の下の閉じたチャット画面の menu、その子の Chat（ChatBot）と Chat Bubbles）を作る。
        /// スプライト（roundedSprite16。cornerRadius の既定 16 で選ばれる）と、FadeByScreenOrWorld.shader の背景マテリアル（自分の発言・アバターの発言で _MainColor を変える）を与え、
        /// textPadding は既定と区別できる 7 にする。AddBubble がコルーチンを始めないよう autoScrollOnNewMessage は false にする。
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
            SetField(scene.ChatBot, "textPadding", TextPadding);

            scene.Sprite = NewSprite();
            SetField(scene.ChatBot, "roundedSprite16", scene.Sprite);
            Assert.That((int)GetField(scene.ChatBot, "cornerRadius"), Is.LessThanOrEqualTo(16), "ハーネス: cornerRadius の既定で roundedSprite16 が選ばれない");

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(BubbleShaderPath);
            Assert.That(shader, Is.Not.Null, "ハーネス: " + BubbleShaderPath + " を読めない");
            scene.PlayerMaterial = NewMaterial(shader, "PlayerBubble (test)", PlayerMainColor);
            scene.AiMaterial = NewMaterial(shader, "AiBubble (test)", AiMainColor);
            SetField(scene.ChatBot, "playerMaterial", scene.PlayerMaterial);
            SetField(scene.ChatBot, "aiMaterial", scene.AiMaterial);

            scene.PlayerColor = (Color)GetField(scene.ChatBot, "playerColor");
            scene.AiColor = (Color)GetField(scene.ChatBot, "aiColor");

            Assert.That(rootCanvas.isRootCanvas, Is.True, "ハーネス: 場面のルートの Canvas がルートになっていない");
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");
            return scene;
        }

        private Sprite NewSprite()
        {
            var texture = new Texture2D(32, 32);
            _assets.Add(texture);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(8, 8, 8, 8));
            sprite.name = "Rounded (test)";
            _assets.Add(sprite);
            return sprite;
        }

        private Material NewMaterial(Shader shader, string name, Color mainColor)
        {
            var material = new Material(shader) { name = name };
            _assets.Add(material);
            Assert.That(material.HasProperty(MainColor), Is.True, "ハーネス: 背景マテリアルのシェーダーに " + MainColor + " が無い");
            material.SetColor(MainColor, mainColor);
            return material;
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

        /// <summary>ChatBot.Initialize() を呼ぶ。中で出た例外は、そのまま出す。</summary>
        private static void Initialize(Scene scene)
        {
            InvokeOn(scene.ChatBot, "Initialize");
        }

        /// <summary>自分の発言（isPlayer）かアバターの発言の吹き出しを 1 つ足す（AddBubble を反射で呼ぶ）。</summary>
        private static BubbleParts AddBubble(Scene scene, bool isPlayer)
        {
            var bubble = InvokeOn(scene.ChatBot, "AddBubble", isPlayer ? "player message" : "ai message", isPlayer);
            Assert.That(bubble, Is.Not.Null, "ハーネス: AddBubble が吹き出しを返さない");
            return PartsOf(
                bubble,
                isPlayer ? "自分の発言の吹き出し" : "アバターの発言の吹き出し",
                isPlayer ? scene.PlayerColor : scene.AiColor,
                isPlayer ? scene.PlayerMaterial : scene.AiMaterial);
        }

        /// <summary>ChatBot の入力欄（inputBubble）。背景は自分の発言の色で、マテリアルを持たない。</summary>
        private static BubbleParts InputBubbleOf(Scene scene)
        {
            var input = GetField(scene.ChatBot, "inputBubble");
            Assert.That(input, Is.Not.Null, "ハーネス: Initialize の後も inputBubble が無い");
            return PartsOf(input, "入力欄", scene.PlayerColor, null);
        }

        private static BubbleParts PartsOf(object bubble, string name, Color bubbleColor, Material material)
        {
            var parts = new BubbleParts
            {
                Name = name,
                Bubble = bubble,
                Text = (RectTransform)InvokeOn(bubble, "GetRectTransform"),
                Outer = (RectTransform)InvokeOn(bubble, "GetOuterRectTransform"),
                BubbleColor = bubbleColor,
                Material = material,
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
            Assert.That(borders.Count, Is.EqualTo(1), target.Name + " の枠線（" + BorderName + "）の数");
            var image = borders[0].GetComponent<Image>();
            Assert.That(image, Is.Not.Null, target.Name + " の枠線（" + BorderName + "）に Image が無い");
            return image;
        }

        /// <summary>
        /// 枠線の矩形が、背景の矩形を四辺それぞれ width だけ外へ広げたものであることを、文字の GameObject のローカル座標で確かめる。
        /// 文字の sizeDelta を変えて（文字が伸びたときの ContentSizeFitter と同じ）背景が伸び縮みした後も確かめる。
        /// </summary>
        private static void ExpectBorderGeometry(BubbleParts target, float width)
        {
            Assert.That(target.Outer.localScale, Is.EqualTo(Vector3.one), "ハーネス: " + target.Name + " の背景の localScale が 1 ではなく、背景と文字のローカル座標の px がずれる");

            var grow = new Vector2(37.5f, 81.25f);
            var before = RectIn(target.Outer, target.Text);
            target.Text.sizeDelta += grow;
            var after = RectIn(target.Outer, target.Text);
            Assert.That(after.size, Is.Not.EqualTo(before.size), "ハーネス: 文字の sizeDelta を変えても " + target.Name + " の背景の大きさが変わらない");
            target.Text.sizeDelta -= grow;
            ExpectRect(RectIn(target.Outer, target.Text), before, "ハーネス: 文字の sizeDelta を戻した後の " + target.Name + " の背景の矩形");

            var border = (RectTransform)FindBorder(target).transform;
            ExpectRect(RectIn(border, target.Text), Expand(before, width), target.Name + " の枠線の矩形（背景の矩形を四辺 " + width + " 広げたもの）");

            target.Text.sizeDelta += grow;
            ExpectRect(RectIn(border, target.Text), Expand(after, width), target.Name + " の文字が伸びた後の枠線の矩形（背景の矩形を四辺 " + width + " 広げたもの）");
        }

        private static void ExpectBubbleBorderMaterial(Scene scene, BubbleParts bubble, bool isPlayer, Color borderColor)
        {
            var backgroundMaterial = BackgroundImage(bubble).material;
            Assert.That(backgroundMaterial, Is.SameAs(isPlayer ? scene.PlayerMaterial : scene.AiMaterial), "ハーネス: " + bubble.Name + " の背景が場面の背景マテリアルを使っていない");

            var borderMaterial = FindBorder(bubble).material;
            Assert.That(borderMaterial, Is.Not.Null, bubble.Name + " の枠線にマテリアルが無い");
            Assert.That(borderMaterial.shader, Is.SameAs(backgroundMaterial.shader), bubble.Name + " の枠線のマテリアルのシェーダーが背景と違う（" + borderMaterial.shader.name + "）");
            Assert.That(borderMaterial.HasProperty(MainColor), Is.True, bubble.Name + " の枠線のマテリアルに " + MainColor + " が無い");
            ExpectColor(borderMaterial.GetColor(MainColor), borderColor, bubble.Name + " の枠線のマテリアルの " + MainColor);

            ExpectColor(scene.PlayerMaterial.GetColor(MainColor), PlayerMainColor, "自分の発言の背景マテリアルの " + MainColor);
            ExpectColor(scene.AiMaterial.GetColor(MainColor), AiMainColor, "アバターの発言の背景マテリアルの " + MainColor);
        }

        /// <summary>枠線が描かれていて、背景より先（後ろ）、かつ文字より先（後ろ）に描かれることを確かめる。</summary>
        private static void ExpectBorderBehind(BubbleParts target, string label)
        {
            var background = BackgroundImage(target);
            var text = target.Text.GetComponent<Text>();
            Assert.That(text, Is.Not.Null, "ハーネス: " + target.Name + " の文字に Text が無い");
            Assert.That(DrawsBefore(background, text), Is.True, "ハーネス: " + label + target.Name + " の背景が文字より後ろに描かれていない（" + DrawDescription(background) + " / " + DrawDescription(text) + "）");
            Assert.That(DrawsBefore(text, background), Is.False, "ハーネス: " + label + target.Name + " で、文字が背景より後ろとも判定される");
            Assert.That(DrawsBefore(text, text), Is.False, "ハーネス: 同じものどうしが前後と判定される");

            var border = FindBorder(target);
            Assert.That(border.isActiveAndEnabled, Is.True, label + target.Name + " の枠線が有効になっていない");

            Assert.That(DrawsBefore(border, background), Is.True, label + target.Name + " の枠線が背景より後ろに描かれていない（枠線 " + DrawDescription(border) + " / 背景 " + DrawDescription(background) + "）");
            Assert.That(DrawsBefore(border, text), Is.True, label + target.Name + " の枠線が文字より後ろに描かれていない（枠線 " + DrawDescription(border) + " / 文字 " + DrawDescription(text) + "）");
        }

        /// <summary>
        /// a が b より先に（後ろに）描かれるか。それぞれが属する Canvas（自身と親のうち最も近い有効な Canvas）が同じなら、その Canvas の下の前順の走査で先のものが先。
        /// 違えば、Canvas.ForceUpdateCanvases の後の renderOrder が小さいものが先。
        /// </summary>
        private static bool DrawsBefore(Graphic a, Graphic b)
        {
            var canvasA = CanvasOf(a);
            var canvasB = CanvasOf(b);
            if (canvasA == canvasB)
            {
                var order = canvasA.GetComponentsInChildren<Transform>(true).ToList();
                return order.IndexOf(a.transform) < order.IndexOf(b.transform);
            }

            return canvasA.renderOrder < canvasB.renderOrder;
        }

        private static Canvas CanvasOf(Graphic graphic)
        {
            var canvas = graphic.GetComponentsInParent<Canvas>(false).FirstOrDefault(c => c.isActiveAndEnabled);
            Assert.That(canvas, Is.Not.Null, "ハーネス: " + graphic.name + " の上に有効な Canvas が無い");
            return canvas;
        }

        private static string DrawDescription(Graphic graphic)
        {
            var canvas = CanvasOf(graphic);
            return graphic.name + ": Canvas " + canvas.name + " override=" + canvas.overrideSorting + " sortingOrder=" + canvas.sortingOrder
                + " renderOrder=" + canvas.renderOrder + " 階層順=" + canvas.GetComponentsInChildren<Transform>(true).ToList().IndexOf(graphic.transform);
        }

        /// <summary>target の 4 隅を space のローカル座標へ移した外接矩形。</summary>
        private static Rect RectIn(RectTransform target, Transform space)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var local = corners.Select(c => (Vector2)space.InverseTransformPoint(c)).ToList();
            return Rect.MinMaxRect(local.Min(p => p.x), local.Min(p => p.y), local.Max(p => p.x), local.Max(p => p.y));
        }

        private static Rect Expand(Rect rect, float amount)
        {
            return Rect.MinMaxRect(rect.xMin - amount, rect.yMin - amount, rect.xMax + amount, rect.yMax + amount);
        }

        private static void ExpectRect(Rect actual, Rect expected, string label)
        {
            var message = label + ": 実際 " + Describe(actual) + "・期待 " + Describe(expected);
            Assert.That(actual.xMin, Is.EqualTo(expected.xMin).Within(Tolerance), message + "（左）");
            Assert.That(actual.yMin, Is.EqualTo(expected.yMin).Within(Tolerance), message + "（下）");
            Assert.That(actual.xMax, Is.EqualTo(expected.xMax).Within(Tolerance), message + "（右）");
            Assert.That(actual.yMax, Is.EqualTo(expected.yMax).Within(Tolerance), message + "（上）");
        }

        private static string Describe(Rect rect)
        {
            return "(" + rect.xMin + ", " + rect.yMin + ")-(" + rect.xMax + ", " + rect.yMax + ")";
        }

        private static void ExpectColor(Color actual, Color expected, string label)
        {
            var message = label + ": 実際 " + actual + "・期待 " + expected;
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(Tolerance), message + "（r）");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(Tolerance), message + "（g）");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(Tolerance), message + "（b）");
            Assert.That(actual.a, Is.EqualTo(expected.a).Within(Tolerance), message + "（a）");
        }

        /// <summary>ChatBot の公開フィールド name（型 type）。無い・公開でない・型が違うときは、その旨で失敗する。</summary>
        private static FieldInfo BorderField(Scene scene, string name, Type type)
        {
            var field = scene.ChatBot.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ChatBot に " + name + " が無い");
            Assert.That(field.IsPublic, Is.True, "ChatBot の " + name + " が公開フィールドではない");
            Assert.That(field.FieldType, Is.EqualTo(type), "ChatBot の " + name + " の型");
            return field;
        }

        private static void SetBorderWidth(Scene scene, float width)
        {
            BorderField(scene, "borderWidth", typeof(float)).SetValue(scene.ChatBot, width);
        }

        private static void SetBorderColor(Scene scene, Color color)
        {
            BorderField(scene, "borderColor", typeof(Color)).SetValue(scene.ChatBot, color);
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
