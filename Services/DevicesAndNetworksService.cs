using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using TiaOpennessApp.Models;

namespace TiaOpennessApp.Services
{
    public class DevicesAndNetworksService
    {
        private readonly Project _project;

        public DevicesAndNetworksService(TiaConnection connection)
        {
            _project = connection.Project;
        }

        public DevicesAndNetworksService(Project project)
        {
            _project = project;
        }

        public List<NetworkDeviceInfo> ExportNetworkDevices()
        {
            var devices = new List<NetworkDeviceInfo>();

            foreach (Device device in EnumerateAllDevices())
            {
                var info = new NetworkDeviceInfo
                {
                    DeviceName = device.Name,
                    StationType = GetTypeName(device) ?? string.Empty,
                };

                foreach (DeviceItem item in EnumerateItems(device))
                {
                    string? orderNumber = GetAttr(item, "OrderNumber");
                    var netIf = GetNetworkInterface(item);

                    if (netIf != null)
                    {
                        Node? node = null;
                        foreach (Node n in netIf.Nodes)
                        {
                            node = n;
                            if (n.ConnectedSubnet != null)
                                break;
                        }

                        IoSystem? masterIoSystem = GetMasterIoSystem(netIf);
                        info.Interfaces.Add(new NetworkInterfaceInfo
                        {
                            InterfaceName = item.Name,
                            InterfaceType = node?.NodeType.ToString() ?? GetInterfaceTypeName(item),
                            IpAddress = GetItemIp(item, netIf, node),
                            Subnet = node?.ConnectedSubnet?.Name ?? "Not connected",
                            MasterIoSystem = SafeIoSystemName(masterIoSystem) ?? string.Empty,
                            MasterIoSystemNumber = SafeIoSystemNumber(masterIoSystem),
                            SubnetMask = GetItemSubnetMask(item, netIf, node),
                            PnDeviceName = GetPnDeviceName(item, netIf, node),
                        });
                    }
                    else if (IsInterfaceItem(item))
                    {
                        info.Interfaces.Add(new NetworkInterfaceInfo
                        {
                            InterfaceName = item.Name,
                            InterfaceType = GetInterfaceTypeName(item),
                            Subnet = "Not connected",
                            SubnetMask = GetItemSubnetMask(item, null, null),
                            PnDeviceName = GetPnDeviceName(item, null, null),
                        });
                    }

                    if (!string.IsNullOrEmpty(orderNumber))
                    {
                        info.Modules.Add(new NetworkModuleInfo
                        {
                            Name = item.Name,
                            TypeName = GetTypeName(item) ?? string.Empty,
                            OrderNumber = orderNumber ?? string.Empty,
                            TypeIdentifier = SafeTypeIdentifier(item),
                            PositionNumber = item.PositionNumber,
                            Firmware = GetFirmware(item),
                            BaseUnit = (GetAttr(item, "BaseUnit") ?? string.Empty).Trim(),
                        });
                    }
                    else
                    {
                        info.ItemsWithoutOrderNumber.Add($"{item.Name} [{SafeTypeIdentifier(item)}]");
                    }
                }

                // GSD stations whose items have no order number at all (old GSDML V1.0 such as the SEW
                // DFE12B, the MOVI-C UHX25...): identify the station by its head (DAP) item and its GSD
                // type identifier, so it is not left out. Stations with any order number keep the
                // usual identification.
                if (info.Modules.Count == 0)
                {
                    DeviceItem? dap = EnumerateItems(device).FirstOrDefault(i => IsGsdHead(SafeTypeIdentifier(i)));
                    if (dap != null)
                    {
                        string identifier = SafeTypeIdentifier(dap);
                        info.Modules.Add(new NetworkModuleInfo
                        {
                            Name = dap.Name,
                            TypeName = GsdHeadTypeName(GetTypeName(dap), identifier),
                            OrderNumber = string.Empty,
                            TypeIdentifier = identifier,
                            PositionNumber = dap.PositionNumber,
                            Firmware = GetFirmware(dap),
                        });
                    }
                }

                info.DeviceOrderNumber = GetDeviceOrderNumber(device, info.Modules);
                devices.Add(info);
            }

            return devices;
        }

        public void PrintNetworkTree()
        {
            var project = _project;
            var devices = ExportNetworkDevices();

            Console.WriteLine($"  Project:  {project.Name} ({project.Version})");
            Console.WriteLine();

            Console.WriteLine($"━━━ NETWORK DEVICES ━━━  ({devices.Count} device(s))");
            if (devices.Count == 0)
            {
                Console.WriteLine("  (No devices in project)");
                return;
            }

            int totalInterfaces = devices.Sum(d => d.Interfaces.Count);
            for (int d = 0; d < devices.Count; d++)
            {
                var dev = devices[d];
                bool lastDevice = d == devices.Count - 1;
                string dConn = lastDevice ? "└── " : "├── ";

                Console.WriteLine($"{dConn}[D] {dev.StationType}  ({dev.DeviceName})  Ref: {dev.DeviceOrderNumber}");
                string dIndent = "  " + (lastDevice ? "    " : "│   ");

                int iCount = dev.Interfaces.Count;
                int mCount = dev.Modules.Count;
                int totalLines = iCount + mCount;
                int lineIndex = 0;

                for (int i = 0; i < iCount; i++)
                {
                    var iface = dev.Interfaces[i];
                    lineIndex++;
                    bool lastLine = lineIndex == totalLines;
                    string conn = lastLine ? "└── " : "├── ";
                    string master = string.IsNullOrEmpty(iface.MasterIoSystem)
                        ? string.Empty
                        : $"  Master: {iface.MasterIoSystem}" + (iface.MasterIoSystemNumber.HasValue ? $" ({iface.MasterIoSystemNumber})" : string.Empty);
                    Console.WriteLine($"{dIndent}{conn}{iface.InterfaceName} ({iface.InterfaceType})  {iface.IpAddress}  @ {iface.Subnet}{master}");
                }

                if (mCount > 0)
                {
                    string mIndent = dIndent + "│   ";

                    if (iCount == 0)
                    {
                        lineIndex++;
                        Console.WriteLine($"{dIndent}├── Modules:");
                    }

                    for (int m = 0; m < mCount; m++)
                    {
                        var mod = dev.Modules[m];
                        lineIndex++;
                        bool lastLine = lineIndex == totalLines;
                        string conn = lastLine ? "└── " : "├── ";
                        Console.WriteLine($"{mIndent}{conn}{mod.Name}  ({mod.TypeName})  {mod.OrderNumber}");
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine($"  Totals: {devices.Count} device(s), {totalInterfaces} interface(s)");
        }

        public void DumpTypeIdentifiers()
        {
            foreach (Device device in EnumerateAllDevices())
            {
                Console.WriteLine($"DEVICE: {device.Name}  TypeIdent={device.TypeIdentifier}");
                foreach (DeviceItem item in EnumerateItems(device))
                {
                    string order = GetAttr(item, "OrderNumber") ?? string.Empty;
                    string? fw = GetAttr(item, "FirmwareVersion");
                    if (fw == null)
                        fw = GetAttr(item, "Firmware");
                    Console.WriteLine($"  ITEM: {item.Name}  TypeIdent={item.TypeIdentifier}  Order={order}  FW={fw ?? string.Empty}");
                }
            }
        }

        internal static IEnumerable<Device> EnumerateAllDevices(Project project)
        {
            var seen = new HashSet<string>();

            foreach (Device device in project.Devices)
                if (seen.Add(device.Name)) yield return device;

            foreach (Device device in project.UngroupedDevicesGroup.Devices)
                if (seen.Add(device.Name)) yield return device;

            foreach (DeviceGroup group in project.DeviceGroups)
                foreach (Device device in EnumerateGroupDevices(group))
                    if (seen.Add(device.Name)) yield return device;
        }

        internal static Device? FindDeviceByName(Project project, string name)
        {
            foreach (Device device in EnumerateAllDevices(project))
            {
                if (device.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return device;
            }
            return null;
        }

        private IEnumerable<Device> EnumerateAllDevices()
        {
            return EnumerateAllDevices(_project);
        }

        private static IEnumerable<Device> EnumerateGroupDevices(DeviceGroup group)
        {
            foreach (Device device in group.Devices)
                yield return device;

            if (group is DeviceUserGroup userGroup)
            {
                foreach (DeviceUserGroup child in userGroup.Groups)
                {
                    foreach (Device device in EnumerateGroupDevices(child))
                        yield return device;
                }
            }
        }

        internal static IEnumerable<DeviceItem> EnumerateItems(Device device)
        {
            var seen = new HashSet<string>();

            foreach (DeviceItem item in device.DeviceItems)
            {
                if (!seen.Add(GetItemKey(item)))
                    continue;
                yield return item;
                foreach (DeviceItem child in EnumerateItemChildren(item, seen))
                    yield return child;
            }
        }

        internal static IEnumerable<DeviceItem> EnumerateItemChildren(DeviceItem item, HashSet<string> seen)
        {
            IEnumerable<DeviceItem> source;
            if (item.DeviceItems != null && item.DeviceItems.Count > 0)
                source = item.DeviceItems.ToList();
            else if (item.Items != null && item.Items.Count > 0)
                source = item.Items.ToList();
            else
                yield break;

            foreach (DeviceItem child in source)
            {
                if (!seen.Add(GetItemKey(child)))
                    continue;
                yield return child;
                foreach (DeviceItem gc in EnumerateItemChildren(child, seen))
                    yield return gc;
            }
        }

        private static string GetItemKey(DeviceItem item)
        {
            try
            {
                if (item.HwIdentifiers != null && item.HwIdentifiers.Count > 0)
                {
                    var ids = item.HwIdentifiers
                        .Select(h => h.Identifier.ToString())
                        .Where(id => id != "0")
                        .ToList();
                    if (ids.Count > 0)
                        return "HW:" + string.Join("+", ids);
                }
            }
            catch { }

            string parentPath = string.Empty;
            try
            {
                var parts = new List<string>();
                HardwareObject container = item.Container;
                while (container is DeviceItem parentItem)
                {
                    parts.Insert(0, parentItem.Name);
                    container = parentItem.Container;
                }
                if (container is Device device)
                    parts.Insert(0, device.Name);
                parentPath = string.Join("/", parts);
            }
            catch { }

            return $"{parentPath}/{item.Name}|pos:{item.PositionNumber}|{item.TypeIdentifier}";
        }

        private static NetworkInterface? GetNetworkInterface(object obj)
        {
            try { return ((IEngineeringServiceProvider)obj).GetService<NetworkInterface>(); }
            catch { return null; }
        }

        private static bool IsInterfaceItem(DeviceItem item)
        {
            return item.Name.IndexOf("interface", StringComparison.OrdinalIgnoreCase) >= 0
                || GetInterfaceTypeName(item).IndexOf("PROFINET", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string GetInterfaceTypeName(DeviceItem item)
        {
            string? value = GetAttr(item, "InterfaceType");
            if (!string.IsNullOrEmpty(value))
                return value ?? string.Empty;
            return item.Name;
        }

        private static string GetItemIp(DeviceItem item, NetworkInterface? netIf, Node? node)
        {
            string[] names = { "IpAddress", "Ipv4Address", "Address" };
            foreach (string name in names)
            {
                string? value;
                if ((value = GetAttr(item, name)) != null) return value;
                if (netIf != null && (value = GetAttr(netIf, name)) != null) return value;
                if (node != null && (value = GetAttr(node, name)) != null) return value;
                if (node?.Parent != null && (value = GetAttr(node.Parent, name)) != null) return value;
            }
            return string.Empty;
        }

        private static string GetItemSubnetMask(DeviceItem item, NetworkInterface? netIf, Node? node)
        {
            string[] names = { "SubnetMask", "IpSubnetMask", "Mask", "NetworkMask" };
            foreach (string name in names)
            {
                string? value;
                if ((value = GetAttr(item, name)) != null) return value;
                if (netIf != null && (value = GetAttr(netIf, name)) != null) return value;
                if (node != null && (value = GetAttr(node, name)) != null) return value;
                if (node?.Parent != null && (value = GetAttr(node.Parent, name)) != null) return value;
            }
            return string.Empty;
        }

        private static string GetPnDeviceName(DeviceItem item, NetworkInterface? netIf, Node? node)
        {
            string[] names = { "PnDeviceName", "PnName", "IoDeviceName", "InterfaceDeviceName" };
            foreach (string name in names)
            {
                string? value;
                if ((value = GetAttr(item, name)) != null) return value;
                if (netIf != null && (value = GetAttr(netIf, name)) != null) return value;
                if (node != null && (value = GetAttr(node, name)) != null) return value;
                if (node?.Parent != null && (value = GetAttr(node.Parent, name)) != null) return value;
            }
            return string.Empty;
        }

        /// <summary>
        /// Nom de l'IO system de la interfície: el que és seu si és controlador,
        /// o al qual està connectada si és IO device. Null si no en té cap.
        /// (El nom determina la constant de sistema "Local~&lt;IO system&gt;".)
        /// </summary>
        private static IoSystem? GetMasterIoSystem(NetworkInterface netIf)
        {
            try
            {
                foreach (IoController controller in netIf.IoControllers)
                {
                    if (controller.IoSystem != null)
                        return controller.IoSystem;
                }
            }
            catch { }

            try
            {
                foreach (IoConnector connector in netIf.IoConnectors)
                {
                    if (connector.ConnectedToIoSystem != null)
                        return connector.ConnectedToIoSystem;
                }
            }
            catch { }

            return null;
        }

        private static string? SafeIoSystemName(IoSystem? ioSystem)
        {
            try { return ioSystem?.Name; }
            catch { return null; }
        }

        private static int? SafeIoSystemNumber(IoSystem? ioSystem)
        {
            try { return ioSystem?.Number; }
            catch { return null; }
        }

        private static string? GetTypeName(object obj)
        {
            try { return (obj as IEngineeringObject)?.GetAttribute("TypeName") as string; }
            catch { return null; }
        }

        /// <summary>Firmware version attribute of a device item ("FirmwareVersion", or "Firmware"); empty if none.</summary>
        private static string GetFirmware(DeviceItem item) =>
            (GetAttr(item, "FirmwareVersion") ?? GetAttr(item, "Firmware") ?? string.Empty).Trim();

        /// <summary>Head (DAP) item of a GSD station: "GSD:&lt;file&gt;.XML/DAP/&lt;id&gt;".</summary>
        internal static bool IsGsdHead(string typeIdentifier) =>
            typeIdentifier.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase)
            && typeIdentifier.IndexOf("/DAP/", StringComparison.OrdinalIgnoreCase) > 0;

        /// <summary>
        /// The TIA type name of the head, unless it is missing or only the generic DAP id ("DIM 1"),
        /// which different products share: then a name built from the GSD file.
        /// </summary>
        internal static string GsdHeadTypeName(string? typeName, string typeIdentifier)
        {
            string dapId = typeIdentifier.Substring(typeIdentifier.LastIndexOf('/') + 1).Trim();
            string name = (typeName ?? string.Empty).Trim();
            return name.Length == 0 || name.Equals(dapId, StringComparison.OrdinalIgnoreCase) ? GsdTypeName(typeIdentifier) : name;
        }

        /// <summary>
        /// Type name for a GSD head without one: "GSD:GSDML-V1.0-SEW-DFE12B-20050318.XML/DAP/DIM 1" →
        /// "SEW-DFE12B DIM 1" (manufacturer/product part of the file name plus the DAP id).
        /// </summary>
        internal static string GsdTypeName(string typeIdentifier)
        {
            string body = typeIdentifier.Substring(4);
            string[] parts = body.Split('/');
            string file = Path.GetFileNameWithoutExtension(parts[0]);
            var words = file.Split('-').ToList();
            if (words.Count > 0 && words[0].Equals("GSDML", StringComparison.OrdinalIgnoreCase))
                words.RemoveAt(0);
            if (words.Count > 0 && words[0].StartsWith("V", StringComparison.OrdinalIgnoreCase) && words[0].Skip(1).All(c => char.IsDigit(c) || c == '.'))
                words.RemoveAt(0);
            while (words.Count > 1 && words[words.Count - 1].All(char.IsDigit))
                words.RemoveAt(words.Count - 1); // dates / times
            string dap = parts.Length > 2 ? parts[parts.Length - 1] : string.Empty;
            return (string.Join("-", words) + " " + dap).Trim();
        }

        private static string SafeTypeIdentifier(DeviceItem item)
        {
            try { return item.TypeIdentifier ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static string? GetAttr(object obj, string name)
        {
            try { return (obj as IEngineeringObject)?.GetAttribute(name) as string; }
            catch { return null; }
        }

        private static string GetDeviceOrderNumber(Device device, List<NetworkModuleInfo> modules)
        {
            string? orderNumber = GetAttr(device, "OrderNumber");
            if (!string.IsNullOrEmpty(orderNumber))
                return orderNumber ?? string.Empty;

            string? typeId = device.TypeIdentifier;
            if (!string.IsNullOrEmpty(typeId) && typeId.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
                return typeId.Substring("OrderNumber:".Length);

            return modules.Count > 0 ? modules[0].OrderNumber : string.Empty;
        }
    }
}