using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace VRMate
{
    /// <summary>A loaded idle clip: the caller's token for it, its length in seconds and its motion name.</summary>
    public struct IdleClip
    {
        public IdleClip(long token, float length)
            : this(token, length, null)
        {
        }

        public IdleClip(long token, float length, string name, int weight = 1)
        {
            Token = token;
            Length = length;
            Name = name;
            Weight = weight;
        }

        public long Token { get; }

        public float Length { get; }

        public static Dictionary<string, int> ParseWeights(string json)
        {
            var weights = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in JObject.Parse(json).Properties())
            {
                int weight;
                if (property.Value.Type == JTokenType.Integer &&
                    int.TryParse(property.Value.ToString(), out weight) && weight >= 0)
                {
                    weights[property.Name] = weight;
                }
            }

            return weights;
        }

        public int Weight { get; }

        /// <summary>Motion name without extension, stable across reloads.</summary>
        public string Name { get; }
    }

    /// <summary>
    /// One clip to copy onto the avatar this frame: pose = lerp(pose, clip at Time, w), with w = Weight for
    /// the upper body's muscles (UpperBody) and w = LowerWeight for the other muscles and the body's position
    /// and rotation.
    /// </summary>
    public struct IdleLayer
    {
        internal IdleLayer(long token, float time, float weight, float lowerWeight)
        {
            Token = token;
            Time = time;
            Weight = weight;
            LowerWeight = lowerWeight;
        }

        public long Token { get; }

        /// <summary>Seconds into the clip, within 0 and its length.</summary>
        public float Time { get; }

        /// <summary>For the upper body. 0 to 1.</summary>
        public float Weight { get; }

        /// <summary>For the rest of the body; equal to Weight while the reach is Full and settled. 0 to 1.</summary>
        public float LowerWeight { get; }
    }

    /// <summary>
    /// With a random source each start draws by weight, excluding the last name in that folder
    /// when possible. Without one the sequence follows list order (name order for talk and think).
    /// Normal clips cross-fade before their end. Talk and think clips loop until the state ends.
    /// Without talk clips the current normal clip repeats. Layers are applied in index
    /// order over upstream's pose, so their weights are chosen to give the shares: upstream 1 - o, one
    /// layer o, and during a cross-fade the outgoing layer o(1 - c) and the incoming layer o * c, where
    /// o = (being idle) * (own idle shown) and c is the cross-fade progress. Every share moves at a
    /// bounded rate, so the pose never jumps. A new clip list waits for the order to wrap, so a clip is
    /// never cut short. While held (SetHold true) the normal order does not move on: the normal clip
    /// stops at the point where it would start fading into the next and keeps that pose; talking,
    /// leaving idle and new lists work as without the hold. While thinking (SetThinking true) and not talking (nor in
    /// the hold after it), a think clip loops the same way, moved into over TalkFadeSeconds even while held; it is
    /// chosen as the talk clip is, with its own remembered name. Talking comes first. When thinking ends
    /// without talking, the order goes on to the normal clip after the one it was at, at once. Without think clips
    /// thinking changes nothing. The avatar's state gives a BodyReach each Advance, and the "being idle" factor is
    /// kept per part of the body: the lower body (and the normal clips' upper body) follows Full, while the talk and
    /// think clips' upper body follows any reach but None. So while sitting (Upper) only talking and thinking show,
    /// on the upper body alone, and standing up or sitting down leaves their upper body where it is. With only
    /// Full and None both factors are the same and every layer's two weights are equal. Not thread-safe; call
    /// from one thread.
    /// </summary>
    public sealed class IdleSequence
    {
        private readonly Func<double> _draw;
        private int _starts;

        public IdleSequence(Func<double> draw = null)
        {
            _draw = draw;
        }

        private int Pick(IdleClip[] clips, string previous)
        {
            if (clips.Length == 1) return 0;

            long total = 0;
            foreach (var clip in clips)
            {
                if (previous == null || !StringComparer.OrdinalIgnoreCase.Equals(previous, clip.Name))
                    total += clip.Weight;
            }

            var ticket = _draw() * total;
            for (var i = 0; i < clips.Length; i++)
            {
                if (previous != null && StringComparer.OrdinalIgnoreCase.Equals(previous, clips[i].Name))
                    continue;
                ticket -= clips[i].Weight;
                if (ticket < 0) return i;
            }

            return 0;
        }

        /// <summary>Between clips, from talking back to the normal order, and between own and upstream idle.</summary>
        public const float CrossFadeSeconds = 1f;

        /// <summary>Into the talk clip: speech starts at once, so the body should settle sooner.</summary>
        public const float TalkFadeSeconds = 0.5f;

        /// <summary>Longer than the usual pause between two sentences, so the body does not swing between them.</summary>
        public const float TalkHoldSeconds = 1.5f;

        /// <summary>Leaving idle (MotionFade.StopFade): dragging or sitting should take the body at once.</summary>
        public const float LeaveIdleSeconds = 0.15f;

        /// <summary>Returning to idle (MotionFade.FadeIn).</summary>
        public const float EnterIdleSeconds = 0.25f;

        /// <summary>
        /// MateEngine never runs below 15 fps; a longer frame (a hitch, a breakpoint) must not move the
        /// pose by more than one such frame would.
        /// </summary>
        public const float MaxDeltaSeconds = 1f / 15f;

        /// <summary>
        /// Without normal clips the order never wraps, so it would never ask for a reload; asking this
        /// often instead picks up files put back (or unlocked) without restarting.
        /// </summary>
        public const float EmptyReloadSeconds = 5f;

        private static readonly IdleClip[] NoClips = new IdleClip[0];

        private enum ClipKind
        {
            Normal,
            Talk,
            Think,
        }

        private IdleClip[] _normal = NoClips;
        private IdleClip[] _talk = NoClips;
        private IdleClip[] _think = NoClips;
        private bool _hasPending;
        private IdleClip[] _pendingNormal = NoClips;
        private IdleClip[] _pendingTalk = NoClips;
        private IdleClip[] _pendingThink = NoClips;

        // How idle the avatar is (p) and how much of the own idle shows over upstream's (s). _idle follows
        // BodyReach.Full; _reached follows any reach but None and gates only the talk and think clips' upper body.
        private float _idle;
        private float _reached;
        private float _own;

        private bool _talkingNow;
        private float _hold;
        private bool _thinkingNow;

        // The walk waits for the boundary or is showing: the normal order must not move on.
        private bool _orderHeld;

        // The shown clip (the outgoing one during a cross-fade) and the incoming one.
        private Playing _current;
        private Playing _incoming;
        private float _mix;
        private float _mixRate;
        private bool _reversing;

        // The normal clip the order is at: talking keeps it, and the return goes to the one after it.
        private int _position;

        // _position before the return from talking started; a return taken back restores it.
        private int _positionBeforeReturn;

        private bool _reloadRequested;

        // The name of the talk clip the last start of talking chose; kept across reloads. A separate flag,
        // since the name itself may be null.
        private bool _talkStarted;
        private string _lastTalkName;

        // The same for think clips, remembered apart from the talk clips' name.
        private bool _thinkStarted;
        private string _lastThinkName;

        // Advance time since the normal list in use became empty (from creation, or from the wrap that
        // emptied it); counted only while it is empty.
        private float _emptyTime;

        public int LayerCount
        {
            get
            {
                if (_current == null || !(Overall > 0f))
                {
                    return 0;
                }

                return _incoming == null ? 1 : 2;
            }
        }

        /// <summary>
        /// Held, with a normal clip stopped where it would start fading into the next and no cross-fade
        /// running: the pose is at a boundary between clips and stays there.
        /// </summary>
        public bool HeldAtBoundary
        {
            get { return _orderHeld && _normal.Length > 0 && _current != null && _current.IsNormal && !Mixing && _current.AtCrossFadeStart; }
        }

        /// <summary>False while upstream's idle shows (or is coming back) because no normal clip is in use.</summary>
        public bool HasNormalClips
        {
            get { return _normal.Length > 0; }
        }

        // The largest share any layer can have; equal to _idle * _own when only Full and None are given.
        private float Overall
        {
            get { return Math.Max(_idle, _reached) * _own; }
        }

        private bool Mixing
        {
            get { return _incoming != null; }
        }

        /// <summary>SetClips without think clips.</summary>
        public void SetClips(IReadOnlyList<IdleClip> normal, IReadOnlyList<IdleClip> talk)
        {
            SetClips(normal, talk, null);
        }

        /// <summary>
        /// Clips whose length is not positive and finite are dropped; null is empty. Used at once when no
        /// normal clips are in use; otherwise all lists wait until the next normal playback cycle
        /// (a later call replaces a waiting one).
        /// </summary>
        public void SetClips(IReadOnlyList<IdleClip> normal, IReadOnlyList<IdleClip> talk, IReadOnlyList<IdleClip> think)
        {
            var validNormal = Valid(normal);
            var validTalk = Valid(talk);
            var validThink = Valid(think);
            if (_normal.Length > 0)
            {
                _hasPending = true;
                _pendingNormal = validNormal;
                _pendingTalk = validTalk;
                _pendingThink = validThink;
                return;
            }

            _hasPending = false;
            _pendingNormal = NoClips;
            _pendingTalk = NoClips;
            _pendingThink = NoClips;
            _normal = validNormal;
            _talk = validTalk;
            _think = validThink;
            if (_normal.Length == 0)
            {
                return;
            }

            _position = _draw == null ? 0 : Pick(_normal, null);
            _positionBeforeReturn = _position;
            _starts = 1;
            RequestReloadIfLast(_position);
            var first = Playing.Normal(_normal, _position);
            if (_current == null)
            {
                _current = first;
                _own = 0f;
                return;
            }

            // Own idle is still fading out to upstream: blend from what shows instead of cutting to the new clip.
            StartMix(first, CrossFadeSeconds);
        }

        /// <summary>Takes effect at the next Advance.</summary>
        public void SetTalking(bool talking)
        {
            if (_talkingNow && !talking)
            {
                _hold = TalkHoldSeconds;
            }

            _talkingNow = talking;
        }

        /// <summary>Takes effect at the next Advance. Unlike talking, ending has no hold.</summary>
        public void SetThinking(bool thinking)
        {
            _thinkingNow = thinking;
        }

        /// <summary>Takes effect at the next Advance. Releasing lets the stopped clip fade into the next one from where it stopped.</summary>
        public void SetHold(bool hold)
        {
            _orderHeld = hold;
        }

        /// <summary>Cancel and disconnect: talking ends without the hold. A later SetTalking(true) talks again.</summary>
        public void EndTalking()
        {
            _talkingNow = false;
            _hold = 0f;
        }

        /// <summary>Advance with idle true as BodyReach.Full and false as BodyReach.None.</summary>
        public void Advance(float delta, bool idle)
        {
            Advance(delta, idle ? BodyReach.Full : BodyReach.None);
        }

        /// <summary>
        /// Moves time by delta seconds (negative or non-finite counts as 0; at most MaxDeltaSeconds).
        /// Leaving Full fades out what Full alone shows over LeaveIdleSeconds and returning brings it back
        /// over EnterIdleSeconds; None does the same for the rest. Once reach is None and nothing shows, the
        /// clips stop where they are and continue from there when reach returns; while sitting (Upper) they
        /// run as when standing, so talking and thinking move on in the same time.
        /// </summary>
        public void Advance(float delta, BodyReach reach)
        {
            if (!(delta > 0f) || float.IsInfinity(delta))
            {
                delta = 0f;
            }

            delta = Math.Min(delta, MaxDeltaSeconds);

            // The hold counts even while the clock is stopped: a sentence that ended while dragging is over.
            if (!_talkingNow && _hold > 0f)
            {
                _hold = Math.Max(0f, _hold - delta);
            }

            var talking = _talkingNow || _hold > 0f;
            var full = reach == BodyReach.Full;
            var reached = reach != BodyReach.None;
            var running = reached || _reached > 0f;
            _idle = full ? MoveTowards(_idle, 1f, delta / EnterIdleSeconds) : MoveTowards(_idle, 0f, delta / LeaveIdleSeconds);
            _reached = reached ? MoveTowards(_reached, 1f, delta / EnterIdleSeconds) : MoveTowards(_reached, 0f, delta / LeaveIdleSeconds);

            // Without own normal clips upstream's idle shows, and a talk or think clip alone would swing between the two.
            var target = ClipKind.Normal;
            if (talking && _normal.Length > 0 && _talk.Length > 0)
            {
                target = ClipKind.Talk;
            }
            else if (!talking && _thinkingNow && _normal.Length > 0 && _think.Length > 0)
            {
                target = ClipKind.Think;
            }

            Steer(target);
            if (running)
            {
                Tick(delta);
            }

            Settle(target, talking);
            CountEmptyTime(delta);
        }

        /// <summary>0 &lt;= index &lt; LayerCount. Layer 0 is the outgoing clip during a cross-fade.</summary>
        public IdleLayer GetLayer(int index)
        {
            if (index < 0 || index >= LayerCount)
            {
                throw new ArgumentOutOfRangeException("index");
            }

            var lower = _idle * _own;
            var upper = UpperShare(_current);
            if (_incoming == null)
            {
                return new IdleLayer(_current.Token, _current.Time, Clamp01(upper), Clamp01(lower));
            }

            var incomingUpper = UpperShare(_incoming);
            if (index == 1)
            {
                return new IdleLayer(_incoming.Token, _incoming.Time, Clamp01(incomingUpper * _mix), Clamp01(lower * _mix));
            }

            return new IdleLayer(_current.Token, _current.Time, Clamp01(OutgoingWeight(upper, incomingUpper)), Clamp01(OutgoingWeight(lower, lower)));
        }

        /// <summary>
        /// The share of the upper body a clip has before the cross-fade splits it: normal clips show only at
        /// Full, talk and think clips at any reach but None. Same as the lower body's _idle * _own at Full or None.
        /// </summary>
        private float UpperShare(Playing clip)
        {
            return (clip.IsNormal ? _idle : _reached) * _own;
        }

        /// <summary>
        /// The outgoing layer's weight that leaves it the share outgoing * (1 - mix) under the incoming layer,
        /// which is applied after it with weight incoming * mix and scales it by (1 - that).
        /// </summary>
        private float OutgoingWeight(float outgoing, float incoming)
        {
            var rest = 1f - incoming * _mix;
            return rest > 0f ? outgoing * (1f - _mix) / rest : 0f;
        }

        /// <summary>
        /// True while the token can still show: it is in a layer (even at weight 0), in the lists in use,
        /// or in the lists waiting for the order to wrap. The caller may free a clip once this is false
        /// and it has not given the token again.
        /// </summary>
        public bool IsInUse(long token)
        {
            if ((_current != null && _current.Token == token) || (_incoming != null && _incoming.Token == token))
            {
                return true;
            }

            return Contains(_normal, token) || Contains(_talk, token) || Contains(_think, token)
                || (_hasPending && (Contains(_pendingNormal, token) || Contains(_pendingTalk, token) || Contains(_pendingThink, token)));
        }

        /// <summary>True once at the last start of each normal playback cycle: the caller reads the folders again.</summary>
        public bool TakeReloadRequest()
        {
            var requested = _reloadRequested;
            _reloadRequested = false;
            return requested;
        }

        /// <summary>
        /// Points a cross-fade at where it should go now. Going back to the clip that is fading out runs
        /// the fade backwards; any other change finishes the fade (at the new speed) before moving on.
        /// </summary>
        private void Steer(ClipKind target)
        {
            if (!Mixing)
            {
                return;
            }

            if (target != ClipKind.Normal && _current.Kind == target && _incoming.Kind != target)
            {
                if (!_reversing)
                {
                    _reversing = true;
                    if (_incoming.IsNormal)
                    {
                        _position = _positionBeforeReturn;
                    }
                }

                _mixRate = 1f / TalkFadeSeconds;
                return;
            }

            if (_reversing)
            {
                // What took the fade back ended again: the incoming clip is the one to go to.
                _reversing = false;
                if (_incoming.IsNormal)
                {
                    _position = _incoming.Index;
                }
            }

            if (target == ClipKind.Normal)
            {
                _mixRate = 1f / CrossFadeSeconds;
                return;
            }

            // A talk or think clip looping into itself keeps its pace; anything else hurries toward it.
            _mixRate = _current.Kind == target && _incoming.Kind == target ? 1f / CrossFadeSeconds : 1f / TalkFadeSeconds;
        }

        /// <summary>Counts whether idle or not: files can be put back while the avatar is dragged or sitting.</summary>
        private void CountEmptyTime(float delta)
        {
            if (_normal.Length > 0)
            {
                return;
            }

            _emptyTime += delta;
            if (_emptyTime >= EmptyReloadSeconds)
            {
                _emptyTime -= EmptyReloadSeconds;
                _reloadRequested = true;
            }
        }

        private void Tick(float delta)
        {
            if (_current != null)
            {
                // Without normal clips there is no next clip to hold back: the last one plays on as it fades out.
                if (_orderHeld && !Mixing && _current.IsNormal && _normal.Length > 0)
                {
                    _current.AdvanceToCrossFadeStart(delta);
                }
                else
                {
                    _current.Advance(delta);
                }
            }

            if (_incoming != null)
            {
                _incoming.Advance(delta);
                _mix = _reversing ? Math.Max(0f, _mix - delta * _mixRate) : Math.Min(1f, _mix + delta * _mixRate);
            }

            _own = MoveTowards(_own, _normal.Length > 0 ? 1f : 0f, delta / CrossFadeSeconds);
        }

        private void Settle(ClipKind target, bool talking)
        {
            if (Mixing)
            {
                if (_reversing && _mix <= 0f)
                {
                    _incoming = null;
                    _reversing = false;
                }
                else if (!_reversing && _mix >= 1f)
                {
                    _current = _incoming;
                    _incoming = null;
                }
            }

            if (_normal.Length == 0)
            {
                // The last clip plays on while the own idle fades out; then upstream's idle shows alone.
                if (_own <= 0f)
                {
                    _current = null;
                    _incoming = null;
                }

                return;
            }

            if (_current == null || Mixing)
            {
                return;
            }

            if (target != ClipKind.Normal)
            {
                if (_current.Kind != target)
                {
                    var clip = target == ClipKind.Talk
                        ? NextLoop(_talk, ref _talkStarted, ref _lastTalkName)
                        : NextLoop(_think, ref _thinkStarted, ref _lastThinkName);
                    StartMix(Playing.Looping(clip, target), TalkFadeSeconds);
                }
                else if (_current.AtCrossFadeStart)
                {
                    // Still the same talk or thought: the clip chosen when it started loops into itself.
                    StartMix(_current.Again(), CrossFadeSeconds);
                }

                return;
            }

            if (!_current.IsNormal)
            {
                StartNext();
                return;
            }

            if (!_current.AtCrossFadeStart || _orderHeld)
            {
                return;
            }

            if (talking)
            {
                // No talk clips: hold the order where it is by repeating the clip. Only a one-clip list asks
                // for a reload here, as it does every time its clip starts.
                if (_normal.Length == 1)
                {
                    _reloadRequested = true;
                }

                StartMix(Playing.Normal(_normal, _position), CrossFadeSeconds);
                return;
            }

            StartNext();
        }

        /// <summary>Starts a normal clip, adopting pending lists after one start per list entry.</summary>
        private void StartNext()
        {
            var before = _position;
            var next = _position + 1;
            var previous = _normal[before].Name;
            if (_draw == null ? next >= _normal.Length : _starts >= _normal.Length)
            {
                if (_hasPending)
                {
                    _normal = _pendingNormal;
                    _talk = _pendingTalk;
                    _think = _pendingThink;
                    _hasPending = false;
                    _pendingNormal = NoClips;
                    _pendingTalk = NoClips;
                    _pendingThink = NoClips;
                }

                if (_normal.Length == 0)
                {
                    _emptyTime = 0f;
                    return;
                }

                _starts = 0;
                next = 0;
                before = _normal.Length - 1;
            }

            if (_draw != null)
            {
                next = Pick(_normal, previous);
                _starts++;
            }

            _positionBeforeReturn = before;
            _position = next;
            RequestReloadIfLast(next);
            StartMix(Playing.Normal(_normal, next), CrossFadeSeconds);
        }

        /// <summary>
        /// The clip whose name is the smallest of those greater than the last start's name; without one
        /// (or before the first start), the smallest name. Of equal names the earlier clip. Compared
        /// rather than found by position, so the order the caller lists the clips in does not matter.
        /// Remembers the chosen name in started and lastName. clips must not be empty.
        /// </summary>
        private IdleClip NextLoop(IdleClip[] clips, ref bool started, ref string lastName)
        {
            if (_draw != null)
            {
                var chosenClip = clips[Pick(clips, lastName)];
                lastName = chosenClip.Name;
                return chosenClip;
            }

            var smallest = 0;
            var next = -1;
            for (var i = 0; i < clips.Length; i++)
            {
                var name = clips[i].Name;
                if (IdleFiles.NameOrder.Compare(name, clips[smallest].Name) < 0)
                {
                    smallest = i;
                }

                if (started && IdleFiles.NameOrder.Compare(name, lastName) > 0 && (next < 0 || IdleFiles.NameOrder.Compare(name, clips[next].Name) < 0))
                {
                    next = i;
                }
            }

            var chosen = clips[next >= 0 ? next : smallest];
            started = true;
            lastName = chosen.Name;
            return chosen;
        }

        private void StartMix(Playing incoming, float seconds)
        {
            _incoming = incoming;
            _mix = 0f;
            _mixRate = 1f / seconds;
            _reversing = false;
        }

        private void RequestReloadIfLast(int index)
        {
            if (_draw == null ? index == _normal.Length - 1 : _starts == _normal.Length)
            {
                _reloadRequested = true;
            }
        }

        private static IdleClip[] Valid(IReadOnlyList<IdleClip> clips)
        {
            if (clips == null)
            {
                return NoClips;
            }

            var valid = new List<IdleClip>(clips.Count);
            for (var i = 0; i < clips.Count; i++)
            {
                var length = clips[i].Length;
                if (clips[i].Weight > 0 && length > 0f && !float.IsInfinity(length))
                {
                    valid.Add(clips[i]);
                }
            }

            return valid.ToArray();
        }

        private static bool Contains(IdleClip[] clips, long token)
        {
            for (var i = 0; i < clips.Length; i++)
            {
                if (clips[i].Token == token)
                {
                    return true;
                }
            }

            return false;
        }

        private static float MoveTowards(float value, float target, float step)
        {
            return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
        }

        private static float Clamp01(float value)
        {
            return value > 1f ? 1f : (value > 0f ? value : 0f);
        }

        private sealed class Playing
        {
            private Playing(long token, float length, int index, ClipKind kind)
            {
                Token = token;
                Length = length;
                Index = index;
                Kind = kind;
            }

            public long Token { get; }

            public float Length { get; }

            /// <summary>Position in the normal list; -1 for a talk or think clip.</summary>
            public int Index { get; }

            public ClipKind Kind { get; }

            public bool IsNormal
            {
                get { return Kind == ClipKind.Normal; }
            }

            public float Time { get; private set; }

            /// <summary>The next clip starts CrossFadeSeconds before the end, so the fade ends with this clip.</summary>
            public bool AtCrossFadeStart
            {
                get { return Time >= Math.Max(0f, Length - CrossFadeSeconds); }
            }

            public static Playing Normal(IdleClip[] clips, int index)
            {
                return new Playing(clips[index].Token, clips[index].Length, index, ClipKind.Normal);
            }

            /// <summary>A talk or think clip, which loops into itself instead of moving on.</summary>
            public static Playing Looping(IdleClip clip, ClipKind kind)
            {
                return new Playing(clip.Token, clip.Length, -1, kind);
            }

            /// <summary>The same clip from its start.</summary>
            public Playing Again()
            {
                return new Playing(Token, Length, Index, Kind);
            }

            /// <summary>Stops at the end: the last pose holds while the next clip fades in.</summary>
            public void Advance(float delta)
            {
                Time = Math.Min(Time + delta, Length);
            }

            /// <summary>
            /// Stops at the cross-fade start, or where it is when already past it (it became the shown
            /// clip during a cross-fade): the held pose never moves back.
            /// </summary>
            public void AdvanceToCrossFadeStart(float delta)
            {
                var start = Math.Max(0f, Length - CrossFadeSeconds);
                if (Time < start)
                {
                    Time = Math.Min(Time + delta, start);
                }
            }
        }
    }
}
