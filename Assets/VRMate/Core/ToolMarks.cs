using System;
using System.Collections.Generic;
using System.Globalization;

namespace VRMate
{
    /// <summary>
    /// Turns the tools the brain called in a reply into the tags shown under the reply's text.
    /// </summary>
    public static class ToolMarks
    {
        private const string Unknown = "ツール";
        private const string FailedSuffix = "（失敗）";

        // The names the brain sends (MCP tools with their server's name from the documented settings), each matched
        // ordinally and exactly. The display names are this avatar's own text: a received name is never shown, so it
        // cannot add a line, a tag or bold text to the bubble.
        private static readonly Dictionary<string, string> DisplayNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "current_time", "時刻" },
            { "google__calendar_list_events", "予定を読む" },
            { "google__calendar_list_calendars", "カレンダー一覧" },
            { "google__calendar_create_event", "予定を登録" },
            { "reminder_set", "リマインド登録" },
            { "reminder_list", "リマインド一覧" },
            { "reminder_cancel", "リマインド取消" },
            { "reminder_reschedule", "リマインド変更" },
            { "memory_save", "記憶に保存" },
            { "memory_search", "記憶を検索" },
            { "conversation_search", "会話を検索" },
            { "conversation_summary", "会話の要約" },
            { "file_list", "ファイル一覧" },
            { "file_read", "ファイルを読む" },
            { "file_write", "ファイルに書く" },
            { "skill_read", "手順を読む" },
            { "show_document", "文書を表示" },
            { "web__search", "Web 検索" },
        };

        /// <summary>
        /// One tag per display name and result, in call order: "display name" for a success and "display name（失敗）"
        /// for a failure. A name not in the table (or null) is shown as "ツール". Calls with the same display name and
        /// result are kept once, where the first of them was, with " ×N" (ASCII digits; "（失敗）×N" for a failure) when
        /// there are two or more. No label contains a line break or a rich text or Markdown mark; empty when there are
        /// no calls.
        /// </summary>
        public static IReadOnlyList<ToolTag> Tags(IReadOnlyList<ToolCall> calls)
        {
            var tags = new List<ToolTag>();
            if (calls == null || calls.Count == 0)
            {
                return tags;
            }

            // The tags grow with the kinds of calls, not with the number of calls.
            var marks = new List<(string DisplayName, bool Ok)>();
            var counts = new Dictionary<(string DisplayName, bool Ok), int>();
            foreach (var call in calls)
            {
                if (call == null)
                {
                    continue;
                }

                string displayName = null;
                if (call.Name != null)
                {
                    DisplayNames.TryGetValue(call.Name, out displayName);
                }

                var mark = (displayName, call.Ok);
                int count;
                if (counts.TryGetValue(mark, out count))
                {
                    counts[mark] = count + 1;
                }
                else
                {
                    counts[mark] = 1;
                    marks.Add(mark);
                }
            }

            foreach (var mark in marks)
            {
                var label = mark.DisplayName ?? Unknown;
                if (!mark.Ok)
                {
                    label += FailedSuffix;
                }

                var total = counts[mark];
                if (total > 1)
                {
                    // A failed label already ends in a bracket, so no space goes before the count there.
                    label += (mark.Ok ? " ×" : "×") + total.ToString(CultureInfo.InvariantCulture);
                }

                tags.Add(new ToolTag(label, mark.Ok));
            }

            return tags;
        }
    }
}
