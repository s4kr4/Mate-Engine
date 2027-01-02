using UnityEngine;
using System.Collections.Generic;
using System.Threading.Tasks;
using LLMUnity;
using UnityEngine.UI;
using System.Collections;
using System.Linq;
using VRMate;

namespace LLMUnitySamples
{
    public class ChatBot : MonoBehaviour
    {
        [Header("Containers")]
        public Transform chatContainer;         
        public Transform inputContainer;        

        [Header("Colors & Font")]
        public Color playerColor = new Color32(81, 164, 81, 255);
        public Color aiColor = new Color32(29, 29, 73, 255);
        public Color fontColor = Color.white;
        public Font font;
        public int fontSize = 16;

        [Header("Bubble Layout")]
        public int bubbleWidth = 600;
        public float textPadding = 10f;
        public float bubbleSpacing = 10f;
        public float bottomPadding = 10f;       
        public Sprite sprite;
        public Sprite roundedSprite16;
        public Sprite roundedSprite32;
        public Sprite roundedSprite64;

        // VRMate: a border around the chat bubbles and the input field.
        [Header("Bubble Border")]
        public Color borderColor = new Color32(201, 210, 230, 255);
        public float borderWidth = 2f;

        [Header("Message Background")]
        [Tooltip("Background transparency (%) for messages and the input field. Text and borders are unchanged.")]
        [MessageTransparency]
        public float messageTransparency;
        public sealed class MessageTransparencyAttribute : PropertyAttribute { }
        private float appliedTransparency = -1f;

        [Header("Bubble Corners")]
        [InspectorName("Corner Cut"), Tooltip("Length cut from each side of a message or input corner at 45 degrees.")]
        public float bubbleCornerRadius = 16f;

        // VRMate: the tags under a reply for the tools it called. Kept fixed rather than following the theme's hue.
        [Header("Tool Tags")]
        public Color toolTagColor = new Color32(58, 74, 104, 255);
        public Color toolTagFailedColor = new Color32(122, 38, 46, 255);
        public Color toolTagFontColor = new Color32(232, 236, 244, 255);
        public int toolTagFontSize = 12;

        [Header("LLM")]
        public LLMCharacter llmCharacter;

        [Header("Input Settings")]
        public string inputPlaceholder = "Message me";

        [Header("Streaming Audio")]
        public AudioSource streamAudioSource;

        [Header("Bubble Materials")]
        public Material playerMaterial;         
        public Material aiMaterial;             
        [Header("Text Materials")]
        public Material playerTextMaterial;      
        public Material aiTextMaterial;        
        [Header("Scroll")]
        public ScrollRect scrollRect;           
        public bool autoScrollOnNewMessage = true;     
        public bool respectUserScroll = true;            

        [Header("History")]
        [Min(0)] public int maxMessages = 100;           
        public bool trimOnlyWhenAtBottom = true;       
        public bool enableOffscreenTrim = false;        

        [Header("Font Colors (per side)")]
        public Color playerFontColor = Color.white;
        public Color aiFontColor = Color.white;

        [Header("Rounded Sprite Radius")]
        [Range(0, 64)]
        public int cornerRadius = 16; 
        private bool layoutDirty;

        private InputBubble inputBubble;
        private GameObject testModeBadge;
        private float normalInputWidth;
        private List<Bubble> chatBubbles = new List<Bubble>();
        private bool blockInput = true;
        private BubbleUI playerUI, aiUI;
        private bool warmUpDone = false;
        private int lastBubbleOutsideFOV = -1;

        private Animator avatarAnimator;
        private Animator lastAvatarAnimator;

        // VRMate: replies come from the brain through SpeechPlayer instead of LLMUnity.
        private SpeechPlayer speechPlayer;
        // VRMate: the Markdown converter rewrites the bubble's text, so replies are written from the raw text kept in Core.
        private ReplyBubbleWriter<Bubble> aiReplyWriter;
        // VRMate: the brain reports push-to-talk; Core subscribes once, shows it in the placeholder and turns heard sentences into player bubbles.
        private VoiceInputDisplay voiceInput;
        // VRMate: opens the closed chat panel when aruka adds text to a bubble or recording starts.
        private ChatPanelAutoOpen autoOpen;
        // VRMate: closes the open chat panel on Esc; upstream closes it only with the mouse.
        private ChatPanelCloseKey closeKey;
        // VRMate: Initialize is called from Start and from VRMateBootstrap at startup; only the first call sets up the bubbles and subscriptions.
        private bool initialized;
        // VRMate: made from playerMaterial and aiMaterial on the first bubble of each side, and destroyed with this ChatBot.
        private Material playerBorderMaterial, aiBorderMaterial;
        // VRMate: both made from aiMaterial when the first tags are shown, each shared by all tags of that kind, and destroyed with this ChatBot.
        private Material toolTagMaterial, toolTagFailedMaterial;
        private const string BorderColorProperty = "_MainColor";


        void Start()
        {
            Initialize();
        }

        // VRMate: the panel starts inactive and Start waits until it is first opened, so VRMateBootstrap calls this at
        // startup; replies and heard sentences then reach the bubbles, and open the panel, before it was ever opened.
        public void Initialize()
        {
            if (initialized) return;
            initialized = true;

            avatarAnimator = GetComponent<Animator>();

            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (cornerRadius <= 16) sprite = roundedSprite16;
            else if (cornerRadius <= 32) sprite = roundedSprite32;
            else sprite = roundedSprite64;

            playerUI = new BubbleUI
            {
                sprite = sprite,
                font = font,
                fontSize = fontSize,
                fontColor = playerFontColor,
                bubbleColor = playerColor,
                bottomPosition = 0,
                leftPosition = 0,
                textPadding = textPadding,
                bubbleOffset = bubbleSpacing,
                bubbleWidth = bubbleWidth,
                bubbleHeight = -1,
                borderColor = borderColor,
                borderWidth = borderWidth,
                cornerRadius = bubbleCornerRadius
            };

            aiUI = new BubbleUI
            {
                sprite = sprite,
                font = font,
                fontSize = fontSize,
                fontColor = aiFontColor,
                bubbleColor = aiColor,
                bottomPosition = 0,
                leftPosition = 1,
                textPadding = textPadding,
                bubbleOffset = bubbleSpacing,
                bubbleWidth = bubbleWidth,
                bubbleHeight = -1,
                borderColor = borderColor,
                borderWidth = borderWidth,
                cornerRadius = bubbleCornerRadius
            };

            // The layout group measures the label. Its background and frame extend below it.
            var history = chatContainer.GetComponent<VerticalLayoutGroup>();
            if (history != null)
            {
                var padding = history.padding;
                int frame = Mathf.CeilToInt(textPadding + borderWidth);
                if (padding.bottom < frame)
                    history.padding = new RectOffset(padding.left, padding.right, padding.top, frame);
            }

            Transform inputParent = inputContainer != null ? inputContainer : chatContainer;

            inputBubble = new InputBubble(inputParent, playerUI, "InputBubble", "Loading...");
            ApplyTransparency(inputBubble);
            inputBubble.AddSubmitListener(onInputFieldSubmit);
            inputBubble.AddValueChangedListener(onValueChanged);

            FindAvatarSmart();

            // VRMate: no LLMUnity warm-up or history; input is open as soon as the panel exists.
            var panel = new MenuPanel(this);
            autoOpen = new ChatPanelAutoOpen(panel);
            closeKey = new ChatPanelCloseKey(panel);
            aiReplyWriter = new ReplyBubbleWriter<Bubble>(new AiBubbleView(this));
            voiceInput = new VoiceInputDisplay(inputPlaceholder, new VoiceInputView(this));
            SubscribeSpeechPlayer();
            voiceInput.Attach(BrainLink.Instance);
            warmUpDone = true;
            UpdateConnectionPlaceholder();
            AllowInput();
        }

        void SubscribeSpeechPlayer()
        {
            if (speechPlayer != null || SpeechPlayer.Instance == null) return;
            speechPlayer = SpeechPlayer.Instance;
            speechPlayer.TextAppended += OnSpeechTextAppended;
            speechPlayer.ToolsReported += OnSpeechToolsReported;
            // VRMate: through the event rather than read in Update, so the thinking bubble is added and removed while the
            // panel is closed too (Update does not run then). Read once here for thinking that started before this.
            speechPlayer.ThinkingChanged += OnSpeechThinkingChanged;
            OnSpeechThinkingChanged(speechPlayer.IsThinking);
        }

        void OnDestroy()
        {
            if (speechPlayer != null)
            {
                speechPlayer.TextAppended -= OnSpeechTextAppended;
                speechPlayer.ToolsReported -= OnSpeechToolsReported;
                speechPlayer.ThinkingChanged -= OnSpeechThinkingChanged;
            }
            speechPlayer = null;
            // VRMate: only here, not in OnDisable, so heard sentences still become bubbles while the panel is closed.
            if (voiceInput != null) voiceInput.Detach();
            DestroyMaterial(playerBorderMaterial);
            DestroyMaterial(aiBorderMaterial);
            DestroyMaterial(toolTagMaterial);
            DestroyMaterial(toolTagFailedMaterial);
        }

        void OnSpeechTextAppended(long connection, long turn, string text)
        {
            if (inputBubble == null) return;

            // One AI bubble per reply; the writer starts a new one when the bubble was trimmed.
            // VRMate: a restarted brain counts turns from the start again, so a reply is the connection and turn together.
            // Opened first, so that AddBubble sees the panel active and scrolls to the new bubble.
            autoOpen.OnReply(text);
            aiReplyWriter.Append(connection, turn, text);
        }

        // VRMate: the tools aruka called become tags under the reply's text, opened first as for the reply's text.
        void OnSpeechToolsReported(long connection, long turn, IReadOnlyList<ToolCall> calls)
        {
            if (inputBubble == null) return;
            var tags = ToolMarks.Tags(calls);
            // Without tags the writer shows nothing, so the panel is not opened either.
            if (tags.Count == 0) return;
            // OnReply opens for any non-empty text, and every tag from ToolMarks has a label.
            autoOpen.OnReply(tags[0].Label);
            aiReplyWriter.SetTags(connection, turn, tags);
        }

        // VRMate: the writer shows the dots bubble while thinking; thinking alone does not open the panel.
        void OnSpeechThinkingChanged(bool thinking)
        {
            if (inputBubble == null) return;
            aiReplyWriter.SetThinking(thinking);
        }

        // VRMate: lets the Core writer add, rewrite and check AI bubbles.
        private sealed class AiBubbleView : IReplyBubbleView<Bubble>
        {
            private readonly ChatBot owner;

            public AiBubbleView(ChatBot owner) { this.owner = owner; }

            public Bubble Add(string text) { return owner.AddBubble(text, false); }

            public void Set(Bubble bubble, string text) { bubble.SetText(text); owner.layoutDirty = true; }

            public bool IsShown(Bubble bubble) { return owner.chatBubbles.Contains(bubble); }

            public void SetTags(Bubble bubble, IReadOnlyList<ToolTag> tags) { bubble.SetTags(tags, owner.ToolTagStyle()); owner.layoutDirty = true; }

            public void Remove(Bubble bubble)
            {
                int index = owner.chatBubbles.IndexOf(bubble);
                if (index < 0) return;
                owner.chatBubbles.Remove(bubble);
                bubble.Destroy();
                // The off-screen trim pending for the next Update counts by position, so it must not reach one bubble further.
                if (index <= owner.lastBubbleOutsideFOV) owner.lastBubbleOutsideFOV--;
                owner.layoutDirty = true;
            }
        }

        // VRMate: lets the Core display add heard sentences as player bubbles and set the placeholder.
        // BrainLink raises heard in arrival order, before SpeechPlayer starts any say of its reply, so it lands above the reply bubble.
        private sealed class VoiceInputView : IVoiceInputView
        {
            private readonly ChatBot owner;

            public VoiceInputView(ChatBot owner) { this.owner = owner; }

            public void AddPlayerBubble(string text) { owner.autoOpen.OnHeard(text); owner.AddBubble(text, true); }

            public void SetPlaceholder(string text) { owner.inputBubble.SetPlaceHolderText(text); }

            public void OnListen(ListenState state) { owner.autoOpen.OnListen(state); }
        }

        // VRMate: the chat panel is the MenuActions menu holding this ChatBot. It is opened the way UISetOnOff opens it,
        // and closed only by the player: by hand, or with Esc through ChatPanelCloseKey. ChatPanelPlacement clears
        // blockMovement on its menu entries, so the avatar can still be moved while it is open; the other blocks stay as
        // MenuActions has them.
        private sealed class MenuPanel : IChatPanel
        {
            private readonly ChatBot owner;
            private readonly WarnOnce warnings = new WarnOnce();
            private GameObject menu;

            public MenuPanel(ChatBot owner) { this.owner = owner; }

            // A panel that cannot be found counts as open, so it is not opened on every notice.
            public bool IsOpen
            {
                get
                {
                    var found = FindMenu();
                    return found == null || found.activeSelf;
                }
            }

            public void Open()
            {
                var found = FindMenu();
                if (found != null) found.SetActive(true);
            }

            // Closes only the chat menu; the other menus and the closing sound are left as they are.
            public void Close()
            {
                var found = FindMenu();
                if (found != null) found.SetActive(false);
            }

            // Searched on the first notice rather than in Initialize, and again while not found, since it is not on
            // a per-frame path; a destroyed menu compares equal to null and is searched again too.
            private GameObject FindMenu()
            {
                if (menu != null) return menu;

                foreach (var actions in GameObject.FindObjectsByType<MenuActions>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    foreach (var entry in actions.menuEntries)
                    {
                        if (entry != null && entry.menu != null && owner.transform.IsChildOf(entry.menu.transform))
                        {
                            menu = entry.menu;
                            return menu;
                        }
                    }
                }

                if (warnings.ShouldWarn("menu"))
                {
                    Debug.LogWarning("[VRMate] no MenuActions menu holds the chat panel; it is not opened automatically or closed with Esc");
                }

                return null;
            }
        }

        // VRMate: Core writes the placeholder only when its text changes, so this is cheap to call every frame.
        void UpdateConnectionPlaceholder()
        {
            voiceInput.Tick(BrainLink.Instance != null && BrainLink.Instance.IsConnected);
        }

        void FindAvatarSmart()
        {
            Animator found = null;
            var loader = FindFirstObjectByType<VRMLoader>();
            if (loader != null)
            {
                var current = loader.GetCurrentModel();
                if (current != null) found = current.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a && a.gameObject.activeInHierarchy);
            }
            if (found == null)
            {
                var modelParent = GameObject.Find("Model");
                if (modelParent != null) found = modelParent.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a && a.gameObject.activeInHierarchy);
            }
            if (found == null)
            {
                var all = GameObject.FindObjectsByType<Animator>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                found = all.FirstOrDefault(a => a && a.isActiveAndEnabled);
            }
            if (found != avatarAnimator)
            {
                avatarAnimator = found;
                lastAvatarAnimator = avatarAnimator;
            }
        }

        void RefreshAvatarIfChanged()
        {
            if (avatarAnimator == null || lastAvatarAnimator == null || avatarAnimator != lastAvatarAnimator)
            {
                FindAvatarSmart();
            }
        }


        private void MarkLayoutDirty()
        {
            layoutDirty = true;
        }

        void OnDisable()
        {
            if (streamAudioSource != null && streamAudioSource.isPlaying)
            {
                streamAudioSource.Stop();
                streamAudioSource.volume = 1f;
            }
        }

#if UNITY_EDITOR
        public void PreviewMessages()
        {
            Initialize();
            new MenuPanel(this).Open();
            if (chatBubbles.Count != 0) return;
            AddBubble("こんにちは！ 背景の濃さはどう？", true);
            AddBubble("スライダーを動かしてみてね。", false);
        }
#endif

        private void ApplyTransparency(Bubble bubble)
        {
            var color = bubble.bubbleUI.bubbleColor;
            color.a *= 1f - Mathf.Clamp01(messageTransparency / 100f);
            bubble.GetOuterRectTransform().GetComponent<Image>().color = color;
        }

        Bubble AddBubble(string message, bool isPlayerMessage)
        {
            var ui = isPlayerMessage ? playerUI : aiUI;
            Bubble bubble = new Bubble(chatContainer, ui, isPlayerMessage ? "PlayerBubble" : "AIBubble", message);
            ApplyTransparency(bubble);
            bubble.EnableSelection();
            chatBubbles.Add(bubble);
            bubble.OnResize(MarkLayoutDirty);

            // VRMate: the background itself rather than the first Image under the text, which need not be it now that the
            // border is an Image under the text too.
            var image = bubble.GetOuterRectTransform().GetComponent<Image>();
            if (image != null)
            {
                image.material = isPlayerMessage ? playerMaterial : aiMaterial;
            }
            var border = bubble.GetBorderImage();
            if (border != null)
            {
                Material m = isPlayerMessage
                    ? BorderMaterial(playerMaterial, ref playerBorderMaterial)
                    : BorderMaterial(aiMaterial, ref aiBorderMaterial);
                if (m != null)
                {
                    border.material = m;
                    // The bubble shader takes its colour from _MainColor and only the alpha from the vertex colour, so
                    // borderColor's alpha would be applied twice if it stayed in Image.color as well.
                    border.color = Color.white;
                }
            }
            var text = bubble.GetRectTransform().GetComponentInChildren<Text>(true);
            if (text != null)
            {
                Material m = isPlayerMessage ? playerTextMaterial : aiTextMaterial;
                if (m != null)
                {
                    text.material = m;
                }
            }

            // VRMate: replies may arrive while the panel is closed, when coroutines cannot start.
            if (isActiveAndEnabled && autoScrollOnNewMessage && (!respectUserScroll || IsAtBottom()))
            {
                StartCoroutine(ScrollToBottomNextFrame());
            }

            TrimHistoryIfNeeded();

            return bubble;
        }

        // VRMate: one copy of each side's bubble material, shared by all its borders (up to maxMessages bubbles), so the
        // border keeps the bubble's shader and fading. A copy, as the bubble material itself must keep its own _MainColor.
        Material BorderMaterial(Material background, ref Material border)
        {
            return TintedCopy(background, ref border, " (Border)", borderColor);
        }

        // VRMate: the tags use the AI bubble's material the way the border does, one copy per colour, so that they fade
        // with the bubble. The colour is set on every call, so a change to the fields shows on the next tags.
        ToolTagUI ToolTagStyle()
        {
            return new ToolTagUI
            {
                color = toolTagColor,
                failedColor = toolTagFailedColor,
                material = TintedCopy(aiMaterial, ref toolTagMaterial, " (Tool Tag)", toolTagColor),
                failedMaterial = TintedCopy(aiMaterial, ref toolTagFailedMaterial, " (Failed Tool Tag)", toolTagFailedColor),
                fontColor = toolTagFontColor,
                fontSize = toolTagFontSize,
                textMaterial = aiTextMaterial
            };
        }

        // VRMate: a copy of background with color in _MainColor, made once into copy; null without a background.
        static Material TintedCopy(Material background, ref Material copy, string suffix, Color color)
        {
            if (background == null) return null;
            if (copy == null) copy = new Material(background) { name = background.name + suffix };
            if (copy.HasProperty(BorderColorProperty)) copy.SetColor(BorderColorProperty, color);
            return copy;
        }

        static void DestroyMaterial(Material material)
        {
            if (material == null) return;
            if (Application.isPlaying) Destroy(material);
            else DestroyImmediate(material);
        }

        void TrimHistoryIfNeeded()
        {
            if (maxMessages <= 0) return;

            if (chatBubbles.Count > maxMessages)
            {
                if (!trimOnlyWhenAtBottom || IsAtBottom())
                {
                    int removeCount = chatBubbles.Count - maxMessages;
                    for (int i = 0; i < removeCount; i++)
                    {
                        chatBubbles[i].Destroy();
                    }
                    chatBubbles.RemoveRange(0, removeCount);
                    UpdateBubblePositions();
                }
            }
        }

        bool IsAtBottom(float tolerance = 0.01f)
        {
            if (scrollRect == null) return true; 
            return scrollRect.verticalNormalizedPosition <= tolerance;
        }

        void ShowLoadedMessages()
        {
            int start = 1;
            int total = llmCharacter.chat.Count;
            if (maxMessages > 0)
                start = Mathf.Max(1, total - maxMessages);

            for (int i = start; i < total; i++)
            {
                AddBubble(llmCharacter.chat[i].content, i % 2 == 1);
            }
            StartCoroutine(ScrollToBottomNextFrame());
        }

        void onInputFieldSubmit(string newText)
        {
            inputBubble.ActivateInputField();
            if (blockInput || newText.Trim() == "" || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            {
                StartCoroutine(BlockInteraction());
                return;
            }
            string message = inputBubble.GetText().Replace("\v", "\n");

            // VRMate: the brain handles interruptions, so input stays open while it is replying.
            var result = BrainLink.Instance != null ? BrainLink.Instance.SendInput(message) : InputSendResult.NotConnected;
            if (result != InputSendResult.Sent)
            {
                if (result == InputSendResult.TooLong) Debug.LogWarning("[VRMate] input is too long to send");
                UpdateConnectionPlaceholder();
                StartCoroutine(BlockInteraction());
                return;
            }

            AddBubble(message, true);
            inputBubble.SetText("");
        }

        private IEnumerator FadeOutStreamAudio(float duration = 0.5f)
        {
            float startVolume = streamAudioSource.volume;

            while (streamAudioSource.volume > 0f)
            {
                streamAudioSource.volume -= startVolume * Time.deltaTime / duration;
                yield return null;
            }

            streamAudioSource.Stop();
            streamAudioSource.volume = startVolume; 
        }

        public void WarmUpCallback()
        {
            warmUpDone = true;
            inputBubble.SetPlaceHolderText(inputPlaceholder);
            AllowInput();
        }

        public void AllowInput()
        {
            blockInput = false;
            inputBubble.ReActivateInputField();
        }

        public void CancelRequests()
        {
            AllowInput();
        }

        IEnumerator<string> BlockInteraction()
        {
            inputBubble.setInteractable(false);
            yield return null;
            inputBubble.setInteractable(true);
            inputBubble.MoveTextEnd();
        }

        void onValueChanged(string newText)
        {
            if (Input.GetKey(KeyCode.Return))
            {
                if (inputBubble.GetText().Trim() == "")
                    inputBubble.SetText("");
            }
        }

        public void UpdateBubblePositions()
        {
            // VRMate: a layout group on chatContainer (the chat panel in the scene has one, with a ContentSizeFitter) places
            // the bubbles and sizes the container on every layout rebuild, setting their anchors to its top-left corner.
            // Positions written here, which count from the bottom, would then hold only until the next rebuild, and put the
            // bubbles above the container in between, so the group is left as the only one to place them.
            // For the same reason the off-screen trim is not judged then: the container's height is the group's, not y, and
            // may not be decided yet (it stays 0 while the panel is closed and until the first rebuild after it opens), so
            // comparing y with it would trim bubbles that are on screen. Checked with enabled rather than isActiveAndEnabled
            // so that this holds while the panel is closed too, when the group places the bubbles as soon as it opens.
            LayoutGroup layoutGroup = chatContainer.GetComponent<LayoutGroup>();
            bool placedByLayoutGroup = layoutGroup != null && layoutGroup.enabled;
            float y = bottomPadding;
            for (int i = chatBubbles.Count - 1; i >= 0; i--)
            {
                Bubble bubble = chatBubbles[i];
                RectTransform childRect = bubble.GetRectTransform();
                if (!placedByLayoutGroup) childRect.anchoredPosition = new Vector2(childRect.anchoredPosition.x, y);

                if (enableOffscreenTrim && !placedByLayoutGroup)
                {
                    float containerHeight = chatContainer.GetComponent<RectTransform>().rect.height;
                    if (y > containerHeight && lastBubbleOutsideFOV == -1)
                    {
                        lastBubbleOutsideFOV = i;
                    }
                }

                y += bubble.GetSize().y + bubbleSpacing;
            }
            if (placedByLayoutGroup) return;
            var contentRect = chatContainer.GetComponent<RectTransform>();
            contentRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, y + bottomPadding);
        }

        // VRMate: use a separate label so typing or a voice prompt cannot hide the mode.
        void RefreshTestModeIndicator()
        {
            bool testing = BrainLink.Instance != null && BrainLink.Instance.IsTestMode;
            if (testing == (testModeBadge != null && testModeBadge.activeSelf)) return;

            const float width = 76f;
            float gap = textPadding + borderWidth + 6f;
            if (testing) normalInputWidth = inputBubble.GetRectTransform().rect.width;
            if (testModeBadge == null)
            {
                testModeBadge = new GameObject("TestModeBadge", typeof(RectTransform), typeof(Image));
                var badge = testModeBadge.GetComponent<Image>();
                var rect = badge.rectTransform;
                rect.SetParent(inputBubble.GetRectTransform(), false);
                rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = Vector2.right * gap;
                rect.sizeDelta = new Vector2(width, 28f);
                badge.color = new Color32(255, 210, 109, 255);
                badge.raycastTarget = false;

                var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                label.rectTransform.SetParent(rect, false);
                inputBubble.SyncParentRectTransform(label.rectTransform);
                label.font = font;
                label.fontSize = 14;
                label.alignment = TextAnchor.MiddleCenter;
                label.color = new Color32(61, 36, 4, 255);
                label.raycastTarget = false;
                label.text = "テスト中";
            }

            // Keep the badge inside the original width, clear of the draft, caret and border.
            inputBubble.SetInputWidth(testing ? normalInputWidth - width - gap : normalInputWidth);
            testModeBadge.SetActive(testing);
        }

        void Update()
        {
            RefreshAvatarIfChanged();
            SubscribeSpeechPlayer();
            voiceInput.Attach(BrainLink.Instance);
            UpdateConnectionPlaceholder();
            RefreshTestModeIndicator();
            // VRMate: moves the thinking dots; while the panel is closed they are not seen, so stopping them then is harmless.
            aiReplyWriter.Tick(Time.deltaTime);
            // VRMate: upstream closes the chat panel only with the mouse, so Esc closes it too. An Esc while the IME is
            // composing cancels the composition and does not close it. The rest of this frame is skipped once Close is called:
            // the input field cannot be focused again, as its caret is in the now inactive menu and cannot be found.
            if (closeKey.OnFrame(Input.GetKeyDown(KeyCode.Escape), Input.compositionString)) return;

            inputBubble.ScrollUnderPointer();
            var events = UnityEngine.EventSystems.EventSystem.current;
            var selected = events != null ? events.currentSelectedGameObject : null;
            if (!inputBubble.inputFocused() && warmUpDone && (selected == null || !selected.GetComponent<MessageSelection>()))
            {
                inputBubble.ActivateInputField();
            }

            if (enableOffscreenTrim && lastBubbleOutsideFOV != -1)
            {
                for (int i = 0; i <= lastBubbleOutsideFOV; i++)
                {
                    chatBubbles[i].Destroy();
                }
                chatBubbles.RemoveRange(0, lastBubbleOutsideFOV + 1);
                lastBubbleOutsideFOV = -1;
                UpdateBubblePositions();
            }
        }

        public void ExitGame()
        {
            Debug.Log("Exit button clicked");
            Application.Quit();
        }

        IEnumerator ScrollToBottomNextFrame()
        {
            yield return null;
            Canvas.ForceUpdateCanvases();
            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 0f; 
        }

        bool onValidateWarning = true;
        void OnValidate()
        {
            if (cornerRadius <= 16) sprite = roundedSprite16;
            else if (cornerRadius <= 32) sprite = roundedSprite32;
            else sprite = roundedSprite64;

            if (onValidateWarning && llmCharacter != null && !llmCharacter.remote && llmCharacter.llm != null && llmCharacter.llm.model == "")
            {
                Debug.LogWarning($"Please select a model in the {llmCharacter.llm.gameObject.name} GameObject!");
                onValidateWarning = false;
            }
        }

        void LateUpdate()
        {
            // VRMate: the input field and bubbles made while the panel was closed lost their overrideSorting, so their
            // backgrounds would hide the text. Checked every frame, before the layout return, because bubbles can be added
            // while the panel is closed again and the first frame after opening need not change the layout.
            EnsureBubbleSorting();
            if (appliedTransparency != messageTransparency)
            {
                if (inputBubble != null) ApplyTransparency(inputBubble);
                foreach (var bubble in chatBubbles) ApplyTransparency(bubble);
                appliedTransparency = messageTransparency;
            }

            if (!layoutDirty) return;
            layoutDirty = false;

            UpdateBubblePositions();
            if (autoScrollOnNewMessage && (!respectUserScroll || IsAtBottom()))
            {
                if (scrollRect != null) scrollRect.verticalNormalizedPosition = 0f;
            }
        }

        // VRMate: an index loop, as this runs every frame for up to maxMessages bubbles.
        void EnsureBubbleSorting()
        {
            if (inputBubble != null)
            {
                inputBubble.EnsureSortingOrder();
                inputBubble.FixCaretSorting();
            }
            for (int i = 0; i < chatBubbles.Count; i++)
            {
                chatBubbles[i].EnsureSortingOrder();
            }
        }

    }
}
