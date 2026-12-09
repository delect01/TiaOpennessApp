namespace TiaOpennessApp.Models.Catalog
{
    /// <summary>
    /// An approved I/O tag template of a module type (catalog table tag_templates). Every module of
    /// that type gets one tag per template: <see cref="Name"/> and <see cref="TagTable"/> may use
    /// {NAME} (the module name, e.g. "UM1_DC") and {DEVICE} (the device, e.g. "122PN"); the address is
    /// the module's I or Q start + <see cref="ByteOffset"/>.<see cref="BitOffset"/>.
    /// </summary>
    public sealed class TagTemplate
    {
        public const string NamePlaceholder = "{NAME}";
        public const string DevicePlaceholder = "{DEVICE}";

        /// <summary>Module type (catalog type key), e.g. UHX65-RV60_08PD.</summary>
        public string TypeKey { get; set; } = string.Empty;

        /// <summary>Tag name pattern, e.g. "{NAME}_in".</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>"I" or "Q".</summary>
        public string IoType { get; set; } = "I";

        public int ByteOffset { get; set; }

        /// <summary>Bit for Bool tags; PLC data types and other types use 0.</summary>
        public int BitOffset { get; set; }

        /// <summary>Elementary type (Bool, Word...) or a PLC data type in quotes ("PD MDX90A_IN").</summary>
        public string DataType { get; set; } = string.Empty;

        /// <summary>Tag table pattern; empty = the device name ("{DEVICE}").</summary>
        public string TagTable { get; set; } = string.Empty;

        public string Comment { get; set; } = string.Empty;

        /// <summary>PLC data type name without quotes, or null for an elementary type.</summary>
        public string? PlcTypeName =>
            DataType.Length > 1 && DataType.StartsWith("\"") && DataType.EndsWith("\"")
                ? DataType.Substring(1, DataType.Length - 2)
                : null;

        public string Expand(string pattern, string moduleName, string deviceName) =>
            (pattern ?? string.Empty).Replace(NamePlaceholder, moduleName).Replace(DevicePlaceholder, deviceName);
    }

    /// <summary>A PLC data type (UDT) as exported by TIA (SimaticML), with its folder in "PLC data types".</summary>
    public sealed class PlcTypeDefinition
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Folder path, e.g. "2_SPECIFIC" ('/' separated); empty = root.</summary>
        public string GroupPath { get; set; } = string.Empty;

        public string Xml { get; set; } = string.Empty;
    }
}
