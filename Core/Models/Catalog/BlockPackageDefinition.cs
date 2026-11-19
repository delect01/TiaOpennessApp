using System.Collections.Generic;

namespace TiaOpennessApp.Models.Catalog
{
    /// <summary>
    /// An approved block package (ROADMAP B2): one or more root blocks plus every FB, FC and PLC data
    /// type they need (and the global DBs the administrator chose to include), with the SimaticML
    /// files stored in the catalog under <c>block-packages\&lt;Id&gt;\</c>. What the package uses but
    /// does not contain is listed as requirements.
    /// </summary>
    public sealed class BlockPackageDefinition
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>Version of the package chosen by the administrator (e.g. "1.0").</summary>
        public string Version { get; set; } = "1.0";
        public string Description { get; set; } = string.Empty;

        /// <summary>Program folder and PLC the package was taken from (information only).</summary>
        public string SourceProgram { get; set; } = string.Empty;
        public string SourcePlc { get; set; } = string.Empty;
        public string CreatedUtc { get; set; } = string.Empty;

        /// <summary>Names of the root blocks.</summary>
        public List<string> Roots { get; set; } = new List<string>();
        public List<BlockPackageMember> Members { get; set; } = new List<BlockPackageMember>();
        public BlockPackageRequirements Requirements { get; set; } = new BlockPackageRequirements();
    }

    /// <summary>One block or PLC data type of a package, in import order.</summary>
    public sealed class BlockPackageMember
    {
        /// <summary>Block, Type or TagTable.</summary>
        public string Kind { get; set; } = "Block";
        /// <summary>FB, FC, OB, GlobalDB, UDT or TagTable.</summary>
        public string BlockType { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>Folder of the block in the source program (e.g. "9_EQC_LIBRARIES/1_BASIC/1_FB").</summary>
        public string GroupPath { get; set; } = string.Empty;
        public int? Number { get; set; }
        public bool? AutoNumber { get; set; }
        public string ProgrammingLanguage { get; set; } = string.Empty;
        public string MemoryLayout { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
        /// <summary>XML file inside the package folder, '/'-separated (e.g. "blocks/1_FB/FB_CP.xml").</summary>
        public string File { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        /// <summary>Root, Dependency, GlobalDb or TagTable.</summary>
        public string Role { get; set; } = BlockPackageRoles.Dependency;
    }

    public static class BlockPackageRoles
    {
        public const string Root = "Root";
        public const string Dependency = "Dependency";
        public const string GlobalDb = "GlobalDb";
        /// <summary>Tag table chosen by the administrator (included whole).</summary>
        public const string TagTable = "TagTable";
    }

    /// <summary>What the package uses but does not contain: the target project must provide it.</summary>
    public sealed class BlockPackageRequirements
    {
        /// <summary>Global DBs used and not included.</summary>
        public List<string> GlobalDbs { get; set; } = new List<string>();
        /// <summary>Instance DBs used (created in each project): DB name and its FB.</summary>
        public List<BlockPackageInstanceDb> InstanceDbs { get; set; } = new List<BlockPackageInstanceDb>();
        /// <summary>PLC tags: name and tag table of the source program.</summary>
        public List<BlockPackageTag> Tags { get; set; } = new List<BlockPackageTag>();
        /// <summary>User constants: name and tag table.</summary>
        public List<BlockPackageTag> Constants { get; set; } = new List<BlockPackageTag>();
        /// <summary>System constants (hardware identifiers such as "MC120~UM1_PD").</summary>
        public List<string> SystemConstants { get; set; } = new List<string>();
        /// <summary>Instance DBs of system instructions (created by TIA): DB name and instruction.</summary>
        public List<BlockPackageInstanceDb> SystemInstanceDbs { get; set; } = new List<BlockPackageInstanceDb>();
    }

    public sealed class BlockPackageInstanceDb
    {
        public string Name { get; set; } = string.Empty;
        /// <summary>FB (instance DB) or instruction (system instance DB).</summary>
        public string Of { get; set; } = string.Empty;
    }

    public sealed class BlockPackageTag
    {
        public string Name { get; set; } = string.Empty;
        public string Table { get; set; } = string.Empty;
    }
}
