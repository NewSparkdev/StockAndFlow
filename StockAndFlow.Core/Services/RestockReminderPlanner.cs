using System;
using System.Collections.Generic;
using System.Linq;
using StockAndFlow.Models;

namespace StockAndFlow.Services
{
    /// <summary>What the planner remembers between runs. Serialized as JSON by the app.</summary>
    public class RestockReminderState
    {
        /// <summary>Items covered by the reminder that is waiting to be shown.</summary>
        public List<Guid> ScheduledIds { get; set; } = new();
        public DateTime? ScheduledFor { get; set; }

        /// <summary>Items the user has already been told about.</summary>
        public List<Guid> NotifiedIds { get; set; } = new();
        public DateTime? NotifiedAt { get; set; }
    }

    public class RestockReminder
    {
        public DateTime When { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
    }

    /// <summary>
    /// Decides whether a restock notification is worth sending, and when.
    ///
    /// Stock only changes while the app is open, so a notification at that moment tells the
    /// user nothing new. The useful one arrives the next morning, away from the app: "these
    /// need ordering today". To stay welcome it speaks up only for an item it has not already
    /// mentioned, and otherwise repeats at most once a week while things are still low.
    /// </summary>
    public static class RestockReminderPlanner
    {
        public const int ReminderHour = 9;
        public static readonly TimeSpan RepeatAfter = TimeSpan.FromDays(7);

        /// <summary>
        /// Returns the reminder to schedule (null means cancel any pending one) and updates
        /// <paramref name="state"/> to match.
        /// </summary>
        public static RestockReminder? Plan(RestockReminderState state, IReadOnlyList<InventoryItem> lowItems, DateTime now)
        {
            // A reminder whose time has passed has been shown: remember what it covered.
            if (state.ScheduledFor.HasValue && state.ScheduledFor.Value <= now)
            {
                state.NotifiedIds = state.ScheduledIds.ToList();
                state.NotifiedAt = state.ScheduledFor;
            }

            state.ScheduledIds = new List<Guid>();
            state.ScheduledFor = null;

            var currentIds = lowItems.Select(i => i.Id).ToHashSet();

            // Restocked items leave the "already told" set, so running low again counts as news.
            state.NotifiedIds = state.NotifiedIds.Where(currentIds.Contains).ToList();

            if (currentIds.Count == 0)
                return null;

            var hasNews = currentIds.Except(state.NotifiedIds).Any();
            var dueForRepeat = !state.NotifiedAt.HasValue || now - state.NotifiedAt.Value >= RepeatAfter;
            if (!hasNews && !dueForRepeat)
                return null;

            var when = NextReminderTime(now);
            state.ScheduledIds = currentIds.ToList();
            state.ScheduledFor = when;

            return new RestockReminder
            {
                When = when,
                Title = lowItems.Count == 1 ? "1 item needs restocking" : $"{lowItems.Count} items need restocking",
                Body = Describe(lowItems)
            };
        }

        /// <summary>The next 9:00 in the morning, local time.</summary>
        public static DateTime NextReminderTime(DateTime now)
        {
            var today = now.Date.AddHours(ReminderHour);
            return now < today ? today : today.AddDays(1);
        }

        private static string Describe(IReadOnlyList<InventoryItem> lowItems)
        {
            // Sold-out items lead: they are the ones already costing sales.
            var names = lowItems
                .OrderByDescending(i => i.IsOutOfStock)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .Select(i => i.Name)
                .ToList();

            return names.Count switch
            {
                1 => $"{names[0]} is at or below its alert level.",
                2 => $"{names[0]} and {names[1]} are at or below their alert levels.",
                3 => $"{names[0]}, {names[1]} and {names[2]} are at or below their alert levels.",
                _ => $"{names[0]}, {names[1]} and {names.Count - 2} more are at or below their alert levels."
            };
        }
    }
}
