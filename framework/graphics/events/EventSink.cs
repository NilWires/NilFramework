// Licensed under the MIT license. See LICENSE in the repository root.
// The public surface follows nanoFramework.Runtime.Events.EventSink, which in nanoFramework receives
// events from the firmware. Here there is no native source: events are the ones posted from managed
// code with PostManagedEvent, and they are delivered at once to the listener of their category.
using System;
using System.Collections;

namespace nanoFramework.Runtime.Events
{
    /// <summary>Routes events by category to one processor, one filter and one listener.</summary>
    public class EventSink
    {
        private sealed class EventInfo
        {
            public IEventListener EventListener;
            public IEventListener EventFilter;
            public IEventProcessor EventProcessor;
            public EventCategory Category;
        }

        private static ArrayList s_eventInfoTable;

        private EventSink() { }

        /// <summary>Sets the listener of a category and tells it that it is connected.</summary>
        public static void AddEventListener(EventCategory eventCategory, IEventListener eventListener)
        {
            GetEventInfo(eventCategory).EventListener = eventListener;
            eventListener.InitializeForEventSource();
        }

        /// <summary>Sets the filter of a category; an event its OnEvent refuses does not reach the listener.</summary>
        public static void AddEventFilter(EventCategory eventCategory, IEventListener eventFilter)
        {
            GetEventInfo(eventCategory).EventFilter = eventFilter;
            eventFilter.InitializeForEventSource();
        }

        /// <summary>Sets the processor that turns the two numbers of an event of a category into an event object.</summary>
        public static void AddEventProcessor(EventCategory eventCategory, IEventProcessor eventProcessor) =>
            GetEventInfo(eventCategory).EventProcessor = eventProcessor;

        /// <summary>Removes the listener of a category if it is this one.</summary>
        public static void RemoveEventListener(EventCategory eventCategory, IEventListener eventListener)
        {
            EventInfo info = GetEventInfo(eventCategory);
            if (info.EventListener == eventListener) info.EventListener = null;
        }

        /// <summary>Removes the filter of a category if it is this one.</summary>
        public static void RemoveEventFilter(EventCategory eventCategory, IEventListener eventFilter)
        {
            EventInfo info = GetEventInfo(eventCategory);
            if (info.EventFilter == eventFilter) info.EventFilter = null;
        }

        /// <summary>Removes the processor of a category if it is this one.</summary>
        public static void RemoveEventProcessor(EventCategory eventCategory, IEventProcessor eventProcessor)
        {
            EventInfo info = GetEventInfo(eventCategory);
            if (info.EventProcessor == eventProcessor) info.EventProcessor = null;
        }

        /// <summary>Delivers an event made in managed code to the filter and the listener of its category.</summary>
        public static void PostManagedEvent(byte category, byte subCategory, ushort data1, uint data2)
        {
            uint data = ((uint)data1 << 16) | ((uint)category << 8) | subCategory;
            DateTime time = DateTime.UtcNow;
            EventInfo info = GetEventInfo((EventCategory)category);
            BaseEvent ev;
            if (info.EventProcessor != null) ev = info.EventProcessor.ProcessEvent(data, data2, time);
            else ev = new GenericEvent { Time = time, Message = subCategory, Category = category, Data = data1 };
            if (info.EventFilter != null && !info.EventFilter.OnEvent(ev)) return;
            if (info.EventListener != null) info.EventListener.OnEvent(ev);
        }

        private static EventInfo GetEventInfo(EventCategory category)
        {
            if (s_eventInfoTable == null) s_eventInfoTable = new ArrayList();
            for (int i = 0; i < s_eventInfoTable.Count; i++)
            {
                EventInfo known = (EventInfo)s_eventInfoTable[i];
                if (known.Category == category) return known;
            }
            EventInfo info = new EventInfo { Category = category };
            s_eventInfoTable.Add(info);
            return info;
        }
    }
}
