using System;

namespace TiaOpennessApp.Models.Generation
{
    public class ModuleSpec
    {
        public string Device { get; set; } = string.Empty;
        public string ModuleName { get; set; } = string.Empty;
        public int? Slot { get; set; }
        public string TypeKey { get; set; } = string.Empty;
        public string? Comment { get; set; }

        /// <summary>
        /// ET 200SP BaseUnit order number as TIA writes it ("6ES7 193-6BP00-0DA0"); empty = not set.
        /// A light BaseUnit (…D…) opens a new potential group, a dark one (…B…) continues the left one.
        /// </summary>
        public string? BaseUnit { get; set; }
    }
}