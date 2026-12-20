#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
#define WDS_WINDOWS
#endif

using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Serialization;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Live system tray: the battery icon shows the real charge level (GetSystemPowerStatus via P/Invoke).
    /// The bar is red when low, green while charging, and a plug icon shows while plugged in.
    /// The Wi-Fi icon dims when the PC is offline.
    /// Hover either icon for details.
    /// </summary>
    public class TrayStatus : MonoBehaviour
    {
        [Header("Battery")]
        public Transform batteryFill;        // scaled in X to show the charge
        public float batteryFillWidth = 0.17f;
        [FormerlySerializedAs("chargingMark")]
        public GameObject plugIcon;          // shown while plugged in
        public HoverTooltip batteryTooltip;

        [Header("Network")]
        public Transform networkIcon;        // its renderers dim when offline
        public HoverTooltip networkTooltip;

        public float refreshSeconds = 3f;

        static readonly Color Normal = new Color(0.95f, 0.96f, 0.98f);
        static readonly Color Low = new Color(1f, 0.35f, 0.30f);
        static readonly Color Charging = new Color(0.35f, 0.90f, 0.45f);
        static readonly Color Offline = new Color(0.45f, 0.48f, 0.55f);

        MaterialPropertyBlock block;
        float nextRefresh;
        volatile string networkText = "Checking network...";
        volatile bool networkUp = true;
        volatile bool checkingNetwork;

        void Update()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + refreshSeconds;
            UpdateBattery();
            UpdateNetwork();
        }

        // ------------------------------------------------------------------ battery

        void UpdateBattery()
        {
            bool hasBattery = false, charging = false, onPower = false;
            int percent = -1, secondsLeft = -1;
#if WDS_WINDOWS
            if (GetSystemPowerStatus(out var s))
            {
                hasBattery = s.BatteryFlag != 128 && s.BatteryFlag != 255;
                charging = (s.BatteryFlag & 8) != 0;
                onPower = s.ACLineStatus == 1;
                percent = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : -1;
                secondsLeft = s.BatteryLifeTime;
            }
#else
            float level = SystemInfo.batteryLevel;
            hasBattery = level >= 0f;
            percent = hasBattery ? Mathf.RoundToInt(level * 100f) : -1;
            charging = SystemInfo.batteryStatus == BatteryStatus.Charging;
            onPower = charging || SystemInfo.batteryStatus == BatteryStatus.Full;
#endif
            if (batteryFill != null)
            {
                float fraction = hasBattery && percent >= 0 ? percent / 100f : 1f;
                float w = Mathf.Max(0.01f, batteryFillWidth * fraction);
                var scale = batteryFill.localScale;
                scale.x = w;
                batteryFill.localScale = scale;
                var pos = batteryFill.localPosition;
                pos.x = -batteryFillWidth * 0.5f + w * 0.5f; // grow from the left
                batteryFill.localPosition = pos;
                SetColor(batteryFill, charging ? Charging : hasBattery && percent >= 0 && percent <= 20 ? Low : Normal);
            }
            if (plugIcon != null) plugIcon.SetActive(onPower || charging);

            if (batteryTooltip != null)
            {
                string text;
                if (!hasBattery) text = onPower ? "No battery  -  plugged in" : "No battery";
                else if (charging) text = "Battery " + percent + "%  -  charging";
                else if (onPower) text = "Battery " + percent + "%  -  plugged in";
                else if (secondsLeft > 0) text = "Battery " + percent + "%  -  about " + (secondsLeft / 3600) + " h " + (secondsLeft / 60 % 60) + " min left";
                else text = "Battery " + percent + "%  remaining";
                batteryTooltip.text = text;
            }
        }

        // ------------------------------------------------------------------ network

        void UpdateNetwork()
        {
            if (!checkingNetwork)
            {
                checkingNetwork = true;
                Task.Run(() =>
                {
                    try { CheckNetwork(); }
                    finally { checkingNetwork = false; }
                });
            }
            if (networkIcon != null)
                foreach (var r in networkIcon.GetComponentsInChildren<Renderer>()) SetColor(r.transform, networkUp ? Normal : Offline);
            if (networkTooltip != null) networkTooltip.text = networkText;
        }

        // Runs on a background thread: listing adapters can take a moment.
        void CheckNetwork()
        {
            try
            {
                string kind = null, name = null;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    var type = nic.NetworkInterfaceType;
                    if (type == NetworkInterfaceType.Loopback || type == NetworkInterfaceType.Tunnel) continue;
                    string description = (nic.Description ?? "").ToLowerInvariant();
                    if (description.Contains("virtual") || description.Contains("vmware") || description.Contains("hyper-v") || description.Contains("pseudo")) continue;
                    if (type == NetworkInterfaceType.Wireless80211) { kind = "Wi-Fi"; name = nic.Name; break; }
                    if (kind == null && (type == NetworkInterfaceType.Ethernet || type == NetworkInterfaceType.GigabitEthernet)) { kind = "Ethernet"; name = nic.Name; }
                }
                bool internet = HasInternet();
                if (kind == null)
                {
                    networkUp = false;
                    networkText = "Not connected";
                }
                else
                {
                    networkUp = internet;
                    networkText = kind + " (" + name + ")  -  " + (internet ? "connected, internet access" : "connected, no internet");
                }
            }
            catch (Exception)
            {
                networkUp = false;
                networkText = "Network status unavailable";
            }
        }

        static bool HasInternet()
        {
#if WDS_WINDOWS
            try { return InternetGetConnectedState(out _, 0); }
            catch (Exception) { return NetworkInterface.GetIsNetworkAvailable(); }
#else
            return NetworkInterface.GetIsNetworkAvailable();
#endif
        }

        // ------------------------------------------------------------------ helpers

        void SetColor(Transform t, Color c)
        {
            var r = t != null ? t.GetComponent<Renderer>() : null;
            if (r == null) return;
            if (block == null) block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            block.SetColor("_EmissionColor", c * 0.6f);
            r.SetPropertyBlock(block);
        }

#if WDS_WINDOWS
        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        [DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetGetConnectedState(out int flags, int reserved);
#endif
    }
}
