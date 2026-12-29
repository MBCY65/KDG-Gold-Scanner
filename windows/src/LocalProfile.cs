// SPDX-License-Identifier: Apache-2.0
#if !LINUX
using System;
using System.Runtime.InteropServices;

namespace KdgNetScanner
{
    internal static class LocalProfile
    {
        // INetworkConnection возвращает GUID по значению, без преобразования через IDispatch.
        [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface INetworkConnection
        {
            [return: MarshalAs(UnmanagedType.Interface)] object GetNetwork();
            bool IsConnectedToInternet { get; }
            bool IsConnected { get; }
            int GetConnectivity();
            Guid GetConnectionId();
            Guid GetAdapterId();
        }

        internal static bool? IsPublic(string adapter)
        {
            try
            {
                Guid selected;
                bool all = String.IsNullOrEmpty(adapter);
                if (!Guid.TryParse(adapter, out selected) && !all) return null;
                var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
                dynamic manager = Activator.CreateInstance(type);
                bool? result = null;
                foreach (dynamic network in manager.GetNetworks(1))
                {
                    foreach (INetworkConnection link in network.GetNetworkConnections())
                    {
                        if (!all && link.GetAdapterId() != selected) continue;
                        if ((int)network.GetCategory() == 0) return true;
                        result = false;
                    }
                }
                return result;
            }
            catch (Exception) { return null; }
        }
    }
}
#endif
