using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Clipard.Core.Diagnostics;

namespace Clipard.Capture.Audio
{
    public sealed class AudioDeviceInfo
    {
        public AudioDeviceInfo(string id, string name, bool isDefault)
        {
            Id = id ?? string.Empty;
            FriendlyName = string.IsNullOrWhiteSpace(name) ? "Unknown device" : name;
            IsDefault = isDefault;
        }

        public string Id { get; }

        public string FriendlyName { get; }

        public bool IsDefault { get; }

        public override string ToString() => FriendlyName;
    }

    public static class AudioDeviceEnumerator
    {
        private const int DataFlowRender = 0;
        private const int DataFlowCapture = 1;
        private const int DeviceStateActive = 1;
        private const int RoleConsole = 0;

        private static readonly Guid FriendlyNameFormat = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
        private const int FriendlyNameProperty = 14;

        public static List<AudioDeviceInfo> GetOutputDevices() => GetDevices(DataFlowRender);

        public static List<AudioDeviceInfo> GetInputDevices() => GetDevices(DataFlowCapture);

        private static List<AudioDeviceInfo> GetDevices(int dataFlow)
        {
            var result = new List<AudioDeviceInfo>();
            WasapiInterop.IMMDeviceEnumerator enumerator = null;
            WasapiInterop.IMMDeviceCollection collection = null;
            string defaultId = null;
            try
            {
                enumerator = WasapiInterop.CreateEnumerator();

                WasapiInterop.IMMDevice defaultDevice;
                int hr = enumerator.GetDefaultAudioEndpoint(dataFlow, RoleConsole, out defaultDevice);
                if (hr >= 0 && defaultDevice != null)
                {
                    defaultDevice.GetId(out defaultId);
                    Marshal.ReleaseComObject(defaultDevice);
                }

                hr = enumerator.EnumAudioEndpoints(dataFlow, DeviceStateActive, out collection);
                if (hr < 0 || collection == null)
                {
                    Log.Warning("Audio device enumeration failed: " + WasapiInterop.Describe(hr));
                    return result;
                }

                uint count;
                hr = collection.GetCount(out count);
                if (hr < 0) return result;

                for (uint i = 0; i < count; i++)
                {
                    WasapiInterop.IMMDevice device;
                    hr = collection.Item(i, out device);
                    if (hr < 0 || device == null) continue;
                    try
                    {
                        string id;
                        device.GetId(out id);
                        string name = GetFriendlyName(device);
                        bool isDefault = !string.IsNullOrEmpty(defaultId) && id == defaultId;
                        result.Add(new AudioDeviceInfo(id, name, isDefault));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            catch (Exception error)
            {
                Log.Warning("Audio device enumeration failed.", error);
            }
            finally
            {
                if (collection != null) Marshal.ReleaseComObject(collection);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }

            result.Sort((a, b) => b.IsDefault.CompareTo(a.IsDefault));
            return result;
        }

        private static string GetFriendlyName(WasapiInterop.IMMDevice device)
        {
            IntPtr storePtr;
            int hr = device.OpenPropertyStore(0, out storePtr);
            if (hr < 0 || storePtr == IntPtr.Zero) return null;
            var store = (WasapiInterop.IPropertyStore)Marshal.GetTypedObjectForIUnknown(storePtr, typeof(WasapiInterop.IPropertyStore));
            try
            {
                var key = new WasapiInterop.PropertyKey { FormatId = FriendlyNameFormat, PropertyId = FriendlyNameProperty };
                WasapiInterop.PropVariant value;
                hr = store.GetValue(ref key, out value);
                if (hr < 0 || value.VariantType != 31 || value.Value == IntPtr.Zero) return null;
                string name = Marshal.PtrToStringUni(value.Value);
                WasapiInterop.PropVariantClear(ref value);
                return name;
            }
            finally
            {
                Marshal.ReleaseComObject(store);
                Marshal.Release(storePtr);
            }
        }
    }
}
