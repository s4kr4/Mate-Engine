using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections.Generic;
using LLMUnity;
using VRMate;

namespace LLMUnitySamples
{
    // The fill and hollow frame share the same eight points along their common edge.
    sealed class ChamferedBubbleImage : Image
    {
        public float frameWidth;
        public float cornerCut;

        static Vector2 Point(Vector2 half, float cut, int index)
        {
            int corner = index / 2;
            bool onVertical = index == 0 || index == 3 || index == 4 || index == 7;
            Vector2 p = half - (onVertical ? Vector2.up : Vector2.right) * cut;
            if (corner == 1 || corner == 2) p.x = -p.x;
            if (corner >= 2) p.y = -p.y;
            return p;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            Vector2 half = rect.size * 0.5f;
            float limit = Mathf.Min(half.x, half.y);
            if (limit <= 0f) return;
            float width = Mathf.Min(frameWidth, limit);
            float cut = Mathf.Clamp(cornerCut, 0f, limit - width);
            // Offset the diagonal by the same perpendicular distance as the straight sides.
            float outerCut = cut + width * (2f - Mathf.Sqrt(2f));
            Vector2 uv = Vector2.one * 0.5f;
            if (sprite != null)
            {
                Vector4 bounds = UnityEngine.Sprites.DataUtility.GetInnerUV(sprite);
                uv = new Vector2(bounds.x + bounds.z, bounds.y + bounds.w) * 0.5f;
            }
            for (int i = 0; i < 8; i++)
            {
                mesh.AddVert(rect.center + Point(half, outerCut, i), color, uv);
                if (width > 0f)
                    mesh.AddVert(rect.center + Point(half - Vector2.one * width, cut, i), color, uv);
            }
            if (width == 0f)
            {
                for (int i = 1; i < 7; i++) mesh.AddTriangle(0, i + 1, i);
                return;
            }
            for (int i = 0; i < 16; i += 2)
            {
                int next = (i + 2) % 16;
                mesh.AddTriangle(i, i + 1, next);
                mesh.AddTriangle(next, i + 1, next + 1);
            }
        }
    }

    struct BubbleUI
    {
        public Sprite sprite;
        public Font font;
        public int fontSize;
        public Color fontColor;
        public Color bubbleColor;
        public float bottomPosition;
        public float leftPosition;
        public float textPadding;
        public float bubbleOffset;
        public float bubbleWidth;
        public float bubbleHeight;
        // VRMate: a border is drawn around the background only when borderWidth is above zero, so the other users of
        // BubbleUI (tooltips, random messages, timers), which leave it at the default, keep their bubbles as they were.
        public Color borderColor;
        public float borderWidth;
        // VRMate: the background's corners are drawn with this radius, and the border's with it plus borderWidth so the two
        // stay concentric, only when it is above zero; the other users of BubbleUI keep the sprite's own corners.
        public float cornerRadius;
    }

    // VRMate: how the tool tags under a reply look. A material that has _MainColor takes the colour from there, as the
    // bubble shader does; without one, the Image's own colour is used.
    struct ToolTagUI
    {
        public Color color;
        public Color failedColor;
        public Material material;
        public Material failedMaterial;
        public Color fontColor;
        public int fontSize;
        public Material textMaterial;
    }

    public class RectTransformResizeHandler : MonoBehaviour
    {
        EmptyCallback callback;

        public void SetCallBack(EmptyCallback callback)
        {
            this.callback = callback;
        }

        void OnRectTransformDimensionsChange()
        {
            callback?.Invoke();
        }
    }

    // VRMate: makes the text's layout height include the tool tags at its bottom, so that whatever sizes the text (its own
    // ContentSizeFitter, or the layout group of the chat container in the scene) leaves room for them, and the background,
    // the border and GetSize, which follow the text's rect, hold them too. Above Text's layout priority so that its height
    // is used; without tags it gives none, and the text is sized by Text alone as before. Empty text adds no line, so a
    // bubble with only tags is as tall as its tags. ExecuteAlways, as LayoutUtility skips behaviours that are not active.
    [ExecuteAlways]
    public class BubbleTagsLayout : MonoBehaviour, ILayoutElement
    {
        Text text;
        float tagsHeight;

        public void SetTagsHeight(Text text, float tagsHeight)
        {
            this.text = text;
            this.tagsHeight = tagsHeight;
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
        }

        public float preferredHeight
        {
            get
            {
                if (tagsHeight <= 0f || text == null) return -1f;
                return (string.IsNullOrEmpty(text.text) ? 0f : text.preferredHeight) + tagsHeight;
            }
        }

        public int layoutPriority => 1;
        public float minWidth => -1f;
        public float preferredWidth => -1f;
        public float flexibleWidth => -1f;
        public float minHeight => -1f;
        public float flexibleHeight => -1f;
        public void CalculateLayoutInputHorizontal() { }
        public void CalculateLayoutInputVertical() { }
    }

    class Bubble
    {
        protected GameObject bubbleObject;
        protected GameObject imageObject;
        // VRMate: null when bubbleUI.borderWidth is not above zero.
        protected GameObject borderObject;
        public BubbleUI bubbleUI;
        // VRMate: kept so that EnsureSortingOrder, which runs every frame for every bubble, does not look them up each time.
        private Canvas textCanvas, imageCanvas, borderCanvas;

        // VRMate: the intended orders are kept in one place, so the first write and the rewrite in EnsureSortingOrder agree.
        protected virtual int TextSortingOrder => 2;
        protected virtual int ImageSortingOrder => 1;
        // VRMate: the border needs its own canvas to be drawn behind the background, which draws first in its own canvas.
        // Not below 1: the chat panel's root canvas is at 0, and a border at 0 or less could fall behind the panel itself.
        // For the chat bubbles this ties with the background; Unity then draws the border first, as it does the background
        // before the text in the input field. ChatBotBubbleBorderTests checks this through renderOrder.
        protected virtual int BorderSortingOrder => 1;

        public Bubble(Transform parent, BubbleUI ui, string name, string message)
        {
            bubbleUI = ui;
            bubbleObject = CreateTextObject(parent, name, message, bubbleUI.bubbleWidth == -1, bubbleUI.bubbleHeight == -1);
            imageObject = CreateImageObject(bubbleObject.transform, "Image");
            SetBubblePosition(bubbleObject.GetComponent<RectTransform>(), imageObject.GetComponent<RectTransform>(), bubbleUI);
            if (bubbleUI.borderWidth > 0) borderObject = CreateBorderObject(bubbleObject.transform, bubbleUI);
            SetSortingOrder(bubbleObject, imageObject);
        }

        // VRMate: Unity does not apply overrideSorting written to a Canvas in an inactive hierarchy, so a bubble made while
        // the chat panel was closed keeps overrideSorting false and its background is drawn over the text. Called every
        // frame while the panel is open; it only reads the canvases when they are already as intended.
        public void EnsureSortingOrder()
        {
            if (textCanvas == null) textCanvas = bubbleObject.GetComponent<Canvas>();
            if (imageCanvas == null) imageCanvas = imageObject.GetComponent<Canvas>();
            if (borderCanvas == null && borderObject != null) borderCanvas = borderObject.GetComponent<Canvas>();
            if (textCanvas.overrideSorting && textCanvas.sortingOrder == TextSortingOrder
                && imageCanvas.overrideSorting && imageCanvas.sortingOrder == ImageSortingOrder
                && (borderCanvas == null || (borderCanvas.overrideSorting && borderCanvas.sortingOrder == BorderSortingOrder))) return;
            SetSortingOrder(bubbleObject, imageObject);
        }

        public void SyncParentRectTransform(RectTransform rectTransform)
        {
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.pivot = new Vector2(0.5f, 0.5f);
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
        }

        protected GameObject CreateTextObject(Transform parent, string name, string message, bool horizontalStretch = true, bool verticalStretch = false)
        {
            // Create a child GameObject for the text
            GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Canvas));
            textObject.transform.SetParent(parent);
            Text textContent = textObject.GetComponent<Text>();

            if (verticalStretch || horizontalStretch)
            {
                ContentSizeFitter contentSizeFitter = textObject.AddComponent<ContentSizeFitter>();
                if (verticalStretch) contentSizeFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                if (horizontalStretch) contentSizeFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            }
            // Add text and font
            textContent.text = message;
            if (bubbleUI.font != null)
                textContent.font = bubbleUI.font;
            textContent.fontSize = bubbleUI.fontSize;
            textContent.color = bubbleUI.fontColor;
            return textObject;
        }

        protected GameObject CreateImageObject(Transform parent, string name)
        {
            GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(ChamferedBubbleImage), typeof(Canvas));
            imageObject.transform.SetParent(parent);
            RectTransform imageRectTransform = imageObject.GetComponent<RectTransform>();
            var bubbleImage = imageObject.GetComponent<ChamferedBubbleImage>();

            bubbleImage.type = Image.Type.Sliced;
            bubbleImage.sprite = bubbleUI.sprite;
            bubbleImage.color = bubbleUI.bubbleColor;
            bubbleImage.cornerCut = bubbleUI.cornerRadius;
            if (bubbleUI.cornerRadius > 0) SetCornerRadius(bubbleImage, bubbleUI.cornerRadius);
            return imageObject;
        }

        // VRMate: a sibling of the background with its own canvas, as a child of the background would be drawn over it.
        // Anchored to the text like the background, so it follows the text's size without waiting for a layout pass.
        GameObject CreateBorderObject(Transform parent, BubbleUI bubbleUI)
        {
            GameObject borderObject = new GameObject("Border", typeof(RectTransform), typeof(ChamferedBubbleImage), typeof(Canvas));
            borderObject.transform.SetParent(parent, false);
            RectTransform borderRectTransform = borderObject.GetComponent<RectTransform>();
            borderRectTransform.localScale = Vector3.one;
            SyncParentRectTransform(borderRectTransform);
            float outset = bubbleUI.textPadding + bubbleUI.borderWidth;
            borderRectTransform.offsetMin = new Vector2(-outset, -outset);
            borderRectTransform.offsetMax = new Vector2(outset, outset);

            var borderImage = borderObject.GetComponent<ChamferedBubbleImage>();
            borderImage.type = Image.Type.Sliced;
            borderImage.sprite = bubbleUI.sprite;
            borderImage.color = bubbleUI.borderColor;
            borderImage.frameWidth = bubbleUI.borderWidth;
            borderImage.cornerCut = bubbleUI.cornerRadius;
            if (bubbleUI.cornerRadius > 0) SetCornerRadius(borderImage, bubbleUI.cornerRadius + bubbleUI.borderWidth);
            // VRMate: the border reaches past the background, and those few pixels should not catch clicks meant for what is behind.
            borderImage.raycastTarget = false;
            return borderObject;
        }

        void SetBubblePosition(RectTransform bubbleRectTransform, RectTransform imageRectTransform, BubbleUI bubbleUI)
        {
            // Set the position of the new bubble at the bottom
            bubbleRectTransform.pivot = new Vector2(bubbleUI.leftPosition, bubbleUI.bottomPosition);
            bubbleRectTransform.anchorMin = new Vector2(bubbleUI.leftPosition, bubbleUI.bottomPosition);
            bubbleRectTransform.anchorMax = new Vector2(bubbleUI.leftPosition, bubbleUI.bottomPosition);
            bubbleRectTransform.localScale = Vector3.one;
            Vector2 anchoredPosition = new Vector2(bubbleUI.bubbleOffset + bubbleUI.textPadding, bubbleUI.bubbleOffset + bubbleUI.textPadding);
            if (bubbleUI.leftPosition == 1) anchoredPosition.x *= -1;
            if (bubbleUI.bottomPosition == 1) anchoredPosition.y *= -1;
            bubbleRectTransform.anchoredPosition = anchoredPosition;

            float width = bubbleUI.bubbleWidth == -1 ? bubbleRectTransform.sizeDelta.x : bubbleUI.bubbleWidth;
            float height = bubbleUI.bubbleHeight == -1 ? bubbleRectTransform.sizeDelta.y : bubbleUI.bubbleHeight;
            bubbleRectTransform.sizeDelta = new Vector2(width - 2 * bubbleUI.textPadding, height - 2 * bubbleUI.textPadding);
            SyncParentRectTransform(imageRectTransform);
            imageRectTransform.offsetMin = new Vector2(-bubbleUI.textPadding, -bubbleUI.textPadding);
            imageRectTransform.offsetMax = new Vector2(bubbleUI.textPadding, bubbleUI.textPadding);
        }

        void SetSortingOrder(GameObject bubbleObject, GameObject imageObject)
        {
            // Set the sorting order to make bubbleObject render behind textObject
            Canvas bubbleCanvas = bubbleObject.GetComponent<Canvas>();
            bubbleCanvas.overrideSorting = true;
            bubbleCanvas.sortingOrder = TextSortingOrder;
            Canvas imageCanvas = imageObject.GetComponent<Canvas>();
            imageCanvas.overrideSorting = true;
            imageCanvas.sortingOrder = ImageSortingOrder;
            if (borderObject != null)
            {
                Canvas borderCanvas = borderObject.GetComponent<Canvas>();
                borderCanvas.overrideSorting = true;
                borderCanvas.sortingOrder = BorderSortingOrder;
            }
        }

        public void OnResize(EmptyCallback callback)
        {
            RectTransformResizeHandler resizeHandler = bubbleObject.AddComponent<RectTransformResizeHandler>();
            resizeHandler.SetCallBack(callback);
        }

        public RectTransform GetRectTransform()
        {
            return bubbleObject.GetComponent<RectTransform>();
        }

        public RectTransform GetOuterRectTransform()
        {
            return imageObject.GetComponent<RectTransform>();
        }

        // VRMate: null when the bubble has no border.
        public Image GetBorderImage()
        {
            return borderObject != null ? borderObject.GetComponent<Image>() : null;
        }

        public Vector2 GetSize()
        {
            return bubbleObject.GetComponent<RectTransform>().sizeDelta + imageObject.GetComponent<RectTransform>().sizeDelta;
        }

        public string GetText()
        {
            return bubbleObject.GetComponent<Text>().text;
        }

        public void SetText(string text)
        {
            bubbleObject.GetComponent<Text>().text = text;
            // VRMate: the gap between the text and the tags depends on whether there is text.
            if (tagObjects.Count > 0) PlaceTags();
        }

        public void Destroy()
        {
            UnityEngine.Object.Destroy(bubbleObject);
        }

        // VRMate: tool tags, each a rounded background with a label, laid out in rows under the body. They are children of
        // the text, anchored to the bottom of its rect, which BubbleTagsLayout makes tall enough for the body and the tags;
        // the body is drawn from the top. So the tags are inside the text's rect, and whatever places and sizes the text,
        // and the background, the border and GetSize that follow it, count them without being told.
        const string ToolTagName = "ToolTag";
        const float TagGapToText = 6f;
        const float TagGapX = 4f;
        const float TagGapY = 4f;
        const float TagPaddingX = 6f;
        const float TagPaddingY = 2f;
        // The corner radius of a tag's background, as a share of its height. The bubble's sprite has corners as wide as a
        // whole tag is tall, and Unity would shrink them to half the height, which draws a pill.
        const float TagCornerRatio = 0.25f;
        private readonly List<GameObject> tagObjects = new List<GameObject>();
        private TagFlowResult tagFlow;

        public void SetTags(IReadOnlyList<ToolTag> tags, ToolTagUI ui)
        {
            foreach (var tagObject in tagObjects) DestroyObject(tagObject);
            tagObjects.Clear();
            tagFlow = null;

            var widths = new List<float>();
            float rowHeight = 0f;
            if (tags != null)
            {
                foreach (var tag in tags)
                {
                    if (tag == null || string.IsNullOrEmpty(tag.Label)) continue;
                    Text label;
                    tagObjects.Add(CreateTagObject(tag, ui, out label));
                    // Whole pixels, so the label is never a fraction wider than the room it is given.
                    widths.Add(Mathf.Ceil(label.preferredWidth) + 2 * TagPaddingX);
                    rowHeight = Mathf.Max(rowHeight, Mathf.Ceil(label.preferredHeight) + 2 * TagPaddingY);
                }
            }

            if (tagObjects.Count > 0)
            {
                float maxWidth = bubbleObject.GetComponent<RectTransform>().sizeDelta.x;
                tagFlow = TagFlow.Layout(widths, maxWidth, rowHeight, TagGapX, TagGapY);
                for (int i = 0; i < tagObjects.Count; i++)
                {
                    tagObjects[i].GetComponent<RectTransform>().sizeDelta = new Vector2(widths[i], rowHeight);
                    SetCornerRadius(tagObjects[i].GetComponent<Image>(), rowHeight * TagCornerRatio);
                }
            }

            PlaceTags();
        }

        GameObject CreateTagObject(ToolTag tag, ToolTagUI ui, out Text label)
        {
            GameObject tagObject = new GameObject(ToolTagName, typeof(RectTransform), typeof(Image));
            tagObject.transform.SetParent(bubbleObject.transform, false);
            RectTransform tagRect = tagObject.GetComponent<RectTransform>();
            // The bottom-left corner of the text's rect, so the tags stay at its bottom as the body grows above them.
            tagRect.anchorMin = Vector2.zero;
            tagRect.anchorMax = Vector2.zero;
            tagRect.pivot = new Vector2(0f, 1f);

            Image background = tagObject.GetComponent<Image>();
            background.type = Image.Type.Sliced;
            background.sprite = bubbleUI.sprite;
            background.raycastTarget = false;
            Material material = tag.Ok ? ui.material : ui.failedMaterial;
            if (material != null)
            {
                background.material = material;
                // The bubble shader takes its colour from _MainColor and only the alpha from the vertex colour.
                background.color = Color.white;
            }
            else
            {
                background.color = tag.Ok ? ui.color : ui.failedColor;
            }

            GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelObject.transform.SetParent(tagObject.transform, false);
            RectTransform labelRect = labelObject.GetComponent<RectTransform>();
            SyncParentRectTransform(labelRect);
            labelRect.offsetMin = new Vector2(TagPaddingX, TagPaddingY);
            labelRect.offsetMax = new Vector2(-TagPaddingX, -TagPaddingY);

            label = labelObject.GetComponent<Text>();
            if (bubbleUI.font != null) label.font = bubbleUI.font;
            label.fontSize = ui.fontSize;
            label.color = ui.fontColor;
            if (ui.textMaterial != null) label.material = ui.textMaterial;
            label.alignment = TextAnchor.MiddleCenter;
            // One line that is never cut, even if the font measures a little wider once the panel is shown.
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = tag.Label;
            return tagObject;
        }

        // Puts the tags at the bottom of the text's rect and makes the rect that much taller than the body (with a gap
        // between them only when there is a body).
        void PlaceTags()
        {
            float tagsHeight = 0f;
            if (tagFlow != null)
            {
                float gap = string.IsNullOrEmpty(GetText()) ? 0f : TagGapToText;
                tagsHeight = gap + tagFlow.Height;
                for (int i = 0; i < tagObjects.Count; i++)
                {
                    TagPosition position = tagFlow.Positions[i];
                    tagObjects[i].GetComponent<RectTransform>().anchoredPosition = new Vector2(position.X, tagFlow.Height - position.Y);
                }
            }

            BubbleTagsLayout layout = bubbleObject.GetComponent<BubbleTagsLayout>();
            if (layout == null)
            {
                if (tagsHeight <= 0f) return;
                layout = bubbleObject.AddComponent<BubbleTagsLayout>();
            }
            layout.SetTagsHeight(bubbleObject.GetComponent<Text>(), tagsHeight);
        }

        // Sets how many pixels of the sprite make one unit, so that the sprite's widest border is drawn radius wide.
        static void SetCornerRadius(Image image, float radius)
        {
            Sprite sprite = image.sprite;
            if (sprite == null || radius <= 0f || image.pixelsPerUnit <= 0f) return;
            Vector4 border = sprite.border;
            float widest = Mathf.Max(Mathf.Max(border.x, border.y), Mathf.Max(border.z, border.w));
            if (widest <= 0f) return;
            image.pixelsPerUnitMultiplier = widest / (image.pixelsPerUnit * radius);
        }

        // Object.Destroy cannot be used outside play mode.
        static void DestroyObject(GameObject target)
        {
            if (target == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }
    }

    class InputBubble : Bubble
    {
        protected GameObject inputFieldObject;
        protected InputField inputField;
        protected GameObject placeholderObject;

        // VRMate: the input field's background is drawn at the text's order; the rewrite below and EnsureSortingOrder read this.
        protected override int ImageSortingOrder => 2;

        public InputBubble(Transform parent, BubbleUI ui, string name, string message, int lineHeight = 4) :
            base(parent, ui, name, emptyLines(message, lineHeight))
        {
            Text textObjext = bubbleObject.GetComponent<Text>();
            RectTransform bubbleRectTransform = bubbleObject.GetComponent<RectTransform>();
            bubbleObject.GetComponent<ContentSizeFitter>().enabled = false;
            placeholderObject = CreatePlaceholderObject(bubbleObject.transform, bubbleRectTransform, textObjext.text);
            inputFieldObject = CreateInputFieldObject(bubbleObject.transform, textObjext, placeholderObject.GetComponent<Text>());
            inputField = inputFieldObject.GetComponent<InputField>();

            // <<< Hier Orders fixen NUR für InputBubble >>>
            Canvas textCanvas = bubbleObject.GetComponent<Canvas>();
            if (textCanvas != null)
            {
                textCanvas.sortingOrder = TextSortingOrder;
            }

            Canvas imgCanvas = imageObject.GetComponent<Canvas>();
            if (imgCanvas != null)
            {
                imgCanvas.sortingOrder = ImageSortingOrder;
            }
        }


        static string emptyLines(string message, int lineHeight)
        {
            string messageLines = message;
            for (int i = 0; i < lineHeight - 1; i++)
                messageLines += "\n";
            return messageLines;
        }

        GameObject CreatePlaceholderObject(Transform parent, RectTransform textRectTransform, string message)
        {
            // Create a child GameObject for the placeholder text
            GameObject placeholderObject = CreateTextObject(parent, "Placeholder", message, false, false);
            RectTransform placeholderRectTransform = placeholderObject.GetComponent<RectTransform>();
            placeholderRectTransform.sizeDelta = textRectTransform.sizeDelta;
            placeholderRectTransform.anchoredPosition = textRectTransform.anchoredPosition;
            placeholderRectTransform.localScale = Vector3.one;
            SyncParentRectTransform(placeholderRectTransform);
            return placeholderObject;
        }

        GameObject CreateInputFieldObject(Transform parent, Text textObject, Text placeholderTextObject)
        {
            GameObject inputFieldObject = new GameObject("InputField", typeof(RectTransform), typeof(InputField), typeof(Canvas));
            inputFieldObject.transform.SetParent(parent);
            inputField = inputFieldObject.GetComponent<InputField>();
            inputField.textComponent = textObject;
            inputField.placeholder = placeholderTextObject;
            inputField.interactable = true;
            inputField.lineType = InputField.LineType.MultiLineSubmit;
            inputField.shouldHideMobileInput = false;
            inputField.shouldActivateOnSelect = true;
            RectTransform inputFieldRect = inputFieldObject.GetComponent<RectTransform>();
            inputFieldRect.localScale = Vector3.one;
            SyncParentRectTransform(inputFieldRect);
            return inputFieldObject;
        }

        public void FixCaretSorting()
        {
            GameObject caret = GameObject.Find($"{inputField.name} Input Caret");
            // Unity may create the caret after activation, during the next canvas rebuild.
            if (caret == null) return;
            Canvas bubbleCanvas = caret.GetComponent<Canvas>();
            if (bubbleCanvas == null)
            {
                bubbleCanvas = caret.AddComponent<Canvas>();
                bubbleCanvas.overrideSorting = true;
                bubbleCanvas.sortingOrder = 3;
            }
        }

        public void AddSubmitListener(UnityEngine.Events.UnityAction<string> onInputFieldSubmit)
        {
            inputField.onSubmit.AddListener(onInputFieldSubmit);
        }

        public void AddValueChangedListener(UnityEngine.Events.UnityAction<string> onValueChanged)
        {
            inputField.onValueChanged.AddListener(onValueChanged);
        }

        public new string GetText()
        {
            return inputField.text;
        }

        public new void SetText(string text)
        {
            inputField.text = text;
            MoveTextEnd();
        }

        public void SetPlaceHolderText(string text)
        {
            placeholderObject.GetComponent<Text>().text = text;
        }

        public bool inputFocused()
        {
            return inputField.isFocused;
        }

        public void MoveTextEnd()
        {
            inputField.MoveTextEnd(true);
        }

        public void setInteractable(bool interactable)
        {
            inputField.interactable = interactable;
        }

        public void SetSelectionColorAlpha(float alpha)
        {
            Color color = inputField.selectionColor;
            color.a = alpha;
            inputField.selectionColor = color;
        }

        public void ActivateInputField()
        {
            inputField.ActivateInputField();
            FixCaretSorting();
        }

        public void ReActivateInputField()
        {
            inputField.DeactivateInputField();
            inputField.Select();
            inputField.ActivateInputField();
        }
    }

}
