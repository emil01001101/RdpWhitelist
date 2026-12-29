// Windows Filtering Platform (WFP) filters. They work even when a security suite has taken over
// Windows Firewall, in which case ordinary firewall rules exist but are not enforced.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;

namespace RdpWhitelist
{
    /// <summary>
    /// A WFP sublayer of our own: one filter blocks all traffic to the port, and higher-weight filters
    /// permit the listed networks. Blocked packets are dropped without an answer.
    /// The filters are persistent: they outlive the service and reboots.
    /// </summary>
    public class WfpPortFilter
    {
        // Must never change: upgrades find and replace existing filters by this key.
        // The last three bytes must be zero; they number the filters.
        static readonly Guid RdpSublayer = new Guid("b1f3c0d2-6a57-4e0e-9d43-5c1e7a900000");
        const int ConditionsPerFilter = 1000;
        const uint NotFoundFilter = 0x80320003, NotFoundSublayer = 0x80320007, AlreadyExists = 0x80320009;

        static readonly Guid InboundTransportV4 = new Guid("5926dfc8-e3cf-4426-a283-dc393f5d0f9d");
        static readonly Guid InboundTransportV6 = new Guid("634a869f-fc23-4b90-b0c1-bf620a36ae6f");
        // Without these, TCP/IP answers blocked packets with RST ("connection refused").
        static readonly Guid DiscardV4 = new Guid("ac4a9833-f69d-4648-b261-6dc84835ef39");
        static readonly Guid DiscardV6 = new Guid("2a6ff955-3b2b-49d2-9848-ad9d72dcaab7");
        static readonly Guid SilentDropV4 = new Guid("eda08606-2494-4d78-89bc-67837c03b969");
        static readonly Guid SilentDropV6 = new Guid("8693cc74-a075-4156-b476-9286eece814e");
        static readonly Guid Protocol = new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
        static readonly Guid LocalPort = new Guid("0c1ba1af-5765-453f-af22-a8f791ac775b");
        static readonly Guid RemoteAddress = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");

        readonly Guid sublayer;
        readonly string name;

        public WfpPortFilter(Guid sublayer, string name) { this.sublayer = sublayer; this.name = name; }

        public static WfpPortFilter ForRdp() { return new WfpPortFilter(RdpSublayer, App.DisplayName); }

        /// <summary>Replaces all filters atomically; on error the previous ones stay. Returns their number.</summary>
        public int Apply(IEnumerable<Network> allowed, ushort port)
        {
            List<Network> all = allowed.ToList();
            all.Add(new Network(IPAddress.Loopback, 8));
            all.Add(Network.Single(IPAddress.IPv6Loopback));
            int count = 0;
            InTransaction(engine =>
            {
                DeleteFilters(engine);
                AddSublayer(engine);
                foreach (bool v4 in new[] { true, false })
                {
                    int index = 0;
                    AddFilter(engine, v4, index++, port, null, false);
                    AddFilter(engine, v4, index++, port, null, true);
                    List<Network> nets = all.Where(n => n.IsV4 == v4).ToList();
                    for (int i = 0; i < nets.Count; i += ConditionsPerFilter)
                        AddFilter(engine, v4, index++, port, nets.Skip(i).Take(ConditionsPerFilter).ToList(), false);
                    count += index;
                }
            });
            return count;
        }

        public void Remove()
        {
            InTransaction(engine =>
            {
                DeleteFilters(engine);
                Guid key = sublayer;
                Check(FwpmSubLayerDeleteByKey0(engine, ref key), NotFoundSublayer);
            });
        }

        /// <summary>How many of our filters actually exist in the WFP engine.</summary>
        public int Count()
        {
            int count = 0;
            WithEngine(engine =>
            {
                foreach (bool v4 in new[] { true, false })
                    for (int i = 0; ; i++)
                    {
                        Guid key = FilterKey(v4, i);
                        IntPtr filter;
                        uint result = FwpmFilterGetByKey0(engine, ref key, out filter);
                        if (result == NotFoundFilter) break;
                        Check(result);
                        FwpmFreeMemory0(ref filter);
                        count++;
                    }
            });
            return count;
        }

        Guid FilterKey(bool v4, int index)
        {
            byte[] b = sublayer.ToByteArray();
            b[13] = (byte)(v4 ? 4 : 6); b[14] = (byte)(index >> 8); b[15] = (byte)index;
            return new Guid(b);
        }

        void DeleteFilters(IntPtr engine)
        {
            foreach (bool v4 in new[] { true, false })
                for (int i = 0; ; i++)
                {
                    Guid key = FilterKey(v4, i);
                    uint result = FwpmFilterDeleteByKey0(engine, ref key);
                    if (result == NotFoundFilter) break;
                    Check(result);
                }
        }

        void AddSublayer(IntPtr engine)
        {
            SubLayer s = new SubLayer();
            s.Key = sublayer;
            s.Name = name;
            s.Flags = 1; // persistent
            s.Weight = 0xFFFF; // evaluated before other products
            Check(FwpmSubLayerAdd0(engine, ref s, IntPtr.Zero), AlreadyExists);
        }

        /// <summary>nets == null: block every address (silent: suppress the answer); otherwise permit the given networks.</summary>
        void AddFilter(IntPtr engine, bool v4, int index, ushort port, List<Network> nets, bool silent)
        {
            List<IntPtr> memory = new List<IntPtr>();
            try
            {
                // Conditions on the same field are combined with OR, different fields with AND.
                List<Condition> conditions = new List<Condition>
                {
                    new Condition { Field = Protocol, Type = 1, Value = (IntPtr)6 },
                    new Condition { Field = Protocol, Type = 1, Value = (IntPtr)17 },
                    new Condition { Field = LocalPort, Type = 2, Value = (IntPtr)port }
                };
                if (nets != null)
                    foreach (Network net in nets)
                    {
                        byte[] address = net.Address.GetAddressBytes();
                        IntPtr p = Marshal.AllocHGlobal(24);
                        memory.Add(p);
                        if (v4)
                        {
                            uint mask = uint.MaxValue << (32 - net.Prefix);
                            uint value = (uint)(address[0] << 24 | address[1] << 16 | address[2] << 8 | address[3]);
                            Marshal.WriteInt32(p, 0, unchecked((int)(value & mask)));
                            Marshal.WriteInt32(p, 4, unchecked((int)mask));
                        }
                        else
                        {
                            Marshal.Copy(address, 0, p, 16);
                            Marshal.WriteByte(p, 16, (byte)net.Prefix);
                        }
                        conditions.Add(new Condition { Field = RemoteAddress, Type = v4 ? 0x100u : 0x101u, Value = p });
                    }

                int size = Marshal.SizeOf(typeof(Condition));
                IntPtr array = Marshal.AllocHGlobal(size * conditions.Count);
                memory.Add(array);
                for (int i = 0; i < conditions.Count; i++) Marshal.StructureToPtr(conditions[i], array + i * size, false);

                Filter f = new Filter();
                f.Key = FilterKey(v4, index);
                f.Name = name + (nets == null ? " - block" : " - permit");
                f.Flags = nets == null ? 1u | 8u : 1u; // persistent; clear the action right so that a permit from another product cannot undo the block
                f.Layer = v4 ? InboundTransportV4 : InboundTransportV6;
                f.SubLayer = sublayer;
                f.WeightType = 1;
                f.Weight = (IntPtr)(nets == null ? 1 : 15);
                f.ConditionCount = (uint)conditions.Count;
                f.Conditions = array;
                f.Action = nets == null ? 0x1001u : 0x1002u;
                if (silent)
                {
                    f.Name = name + " - no answer";
                    f.Flags = 1;
                    f.Layer = v4 ? DiscardV4 : DiscardV6;
                    f.Action = 0x5003; // FWP_ACTION_CALLOUT_TERMINATING
                    f.ActionKey = v4 ? SilentDropV4 : SilentDropV6;
                }
                ulong id;
                Check(FwpmFilterAdd0(engine, ref f, IntPtr.Zero, out id));
            }
            finally { foreach (IntPtr p in memory) Marshal.FreeHGlobal(p); }
        }

        static void WithEngine(Action<IntPtr> action)
        {
            IntPtr engine;
            Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, IntPtr.Zero, out engine));
            try { action(engine); }
            finally { FwpmEngineClose0(engine); }
        }

        static void InTransaction(Action<IntPtr> action)
        {
            WithEngine(engine =>
            {
                Check(FwpmTransactionBegin0(engine, 0));
                bool committed = false;
                try { action(engine); Check(FwpmTransactionCommit0(engine)); committed = true; }
                finally { if (!committed) FwpmTransactionAbort0(engine); }
            });
        }

        static void Check(uint result, uint ignored = 0)
        {
            if (result == 0 || result == ignored) return;
            throw new Win32Exception(unchecked((int)result), "WFP error 0x" + result.ToString("X8"));
        }

        // Structures from fwpmtypes.h, laid out for x64.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SubLayer
        {
            public Guid Key;
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            [MarshalAs(UnmanagedType.LPWStr)] public string Description;
            public uint Flags;
            public IntPtr Provider;
            public uint DataSize;
            public IntPtr Data;
            public ushort Weight;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Condition
        {
            public Guid Field;
            public uint Match; // 0 = equal
            public uint Pad;
            public uint Type;
            public IntPtr Value;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct Filter
        {
            public Guid Key;
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            [MarshalAs(UnmanagedType.LPWStr)] public string Description;
            public uint Flags;
            public IntPtr Provider;
            public uint DataSize;
            public IntPtr Data;
            public Guid Layer;
            public Guid SubLayer;
            public uint WeightType;
            public IntPtr Weight;
            public uint ConditionCount;
            public IntPtr Conditions;
            public uint Action;
            public Guid ActionKey;
            public ulong Context1;
            public ulong Context2;
            public IntPtr Reserved;
            public ulong Id;
            public uint EffectiveWeightType;
            public IntPtr EffectiveWeight;
        }

        [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
        static extern uint FwpmEngineOpen0(string server, uint auth, IntPtr identity, IntPtr session, out IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionAbort0(IntPtr engine);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref SubLayer layer, IntPtr sd);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr sd, out ulong id);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterGetByKey0(IntPtr engine, ref Guid key, out IntPtr filter);
        [DllImport("fwpuclnt.dll")] static extern void FwpmFreeMemory0(ref IntPtr memory);
    }
}
