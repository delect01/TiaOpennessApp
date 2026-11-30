using System.Collections.Generic;

namespace TiaOpennessApp.Models.Generation
{
    public class GenerationDocument
    {
        public List<DeviceSpec> Devices { get; set; } = new List<DeviceSpec>();
        public List<ModuleSpec> Modules { get; set; } = new List<ModuleSpec>();
        public List<SubnetSpec> Subnets { get; set; } = new List<SubnetSpec>();
        public List<InterfaceSpec> Interfaces { get; set; } = new List<InterfaceSpec>();
        public List<IoTagSpec> IoTags { get; set; } = new List<IoTagSpec>();
        public List<ModuleAddressSpec> ModuleAddresses { get; set; } = new List<ModuleAddressSpec>();
        public List<BlockSpec> Blocks { get; set; } = new List<BlockSpec>();

        /// <summary>PLC data types the I/O tags use (imported into the PLC before the tags are created).</summary>
        public List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition> PlcTypes { get; set; } = new List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition>();
    }
}