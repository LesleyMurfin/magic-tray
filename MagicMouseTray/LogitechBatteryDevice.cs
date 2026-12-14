// SPDX-License-Identifier: MIT
// IBatteryDevice implementation for directly-connected (BT/USB) Logitech HID++ 2.0 devices.
//
// EXPERIMENTAL — flag-gated behind Config.EnableThirdParty (default off). No Logitech hardware
// was available to verify this path; it is concrete, buildable scaffolding only.
//
// The HID++ 2.0 negotiation TECHNIQUE (Root feature lookup, then BatteryStatus/UnifiedBattery
// query) is reimplemented from the MIT-licensed project Ithilias/logitray. No source was copied;
// this is an independent C# implementation. See THIRD-PARTY-NOTICES.md.
//
// SCOPE: directly-connected devices only (deviceIndex 0xFF addresses the device itself).
// Unifying/Bolt receivers are out of scope (they require per-paired-device index 1-6) and are
// excluded at discovery time (DeviceRegistry.IsLogitechReceiver).
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MagicMouseTray;

internal sealed class LogitechBatteryDevice : IBatteryDevice
{
    const ushort UP_VENDOR = 0xFF00;   // HID++ vendor-defined collection
    const byte DEV_INDEX   = 0xFF;     // direct-connect: addresses the device itself
    // HID++ software id, the low nibble of byte 3 and the only discriminator the protocol
    // offers between two outstanding requests. It used to be the constant 0x05, which made
    // every Root.GetFeature request byte-identical: Root.GetFeature echoes neither the feature
    // id it was asked for nor anything else that tells two lookups apart, and both lookups in
    // GetBatteryPercent are function 0 on feature index 0. A device that was asleep when the
    // 0x1000 lookup timed out and pushed its answer afterwards therefore had that frame
    // accepted as the reply to the 0x1004 lookup - and byte 4, the Root feature INDEX of
    // 0x1000, was then decoded as a battery percentage. A small index (4, 7, 11) is inside
    // 1..100, so the tray reported a single-digit battery on a full device. Cancelling the
    // read does not flush the input ring, so the stale frame really is waiting there.
    //
    // Rotated once per request instead, 1..15: 0 is reserved by HID++ 2.0 for device-initiated
    // notifications, which is exactly the traffic byte 3 has to be able to refuse.
    static int _swIdSeq;

    static byte NextSwId() => (byte)((uint)Interlocked.Increment(ref _swIdSeq) % 15 + 1);
    const byte SHORT_ID    = 0x10;     // short report: 7 bytes total
    const byte LONG_ID     = 0x11;     // long report: 20 bytes total
    const int  TIMEOUT_MS  = 600;      // mirrors the per-read budget elsewhere in the app

    readonly string _path;

    public string DeviceName { get; } = "Logitech Mouse"; // provisional; name query out of scope
    public string Pid { get; } = "logi";
    public DeviceKind Kind => DeviceKind.LogitechMouse;

    internal LogitechBatteryDevice(string path) => _path = path;

    public int GetBatteryPercent()
    {
        using var handle = HidNative.CreateFile(
            _path,
            HidNative.GENERIC_READ | 0x40000000u /* GENERIC_WRITE */,
            HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
            IntPtr.Zero,
            HidNative.OPEN_EXISTING,
            HidNative.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            Logger.Log($"LOGI_OPEN_FAILED path={_path} err={Marshal.GetLastWin32Error()}");
            return -1;
        }

        // Confirm vendor collection and pick short vs long report length from OutputReportByteLength.
        int reportLen;
        byte reportId;
        if (!HidNative.HidD_GetPreparsedData(handle, out var preparsed)) return -1;
        try
        {
            var caps = new HidNative.HIDP_CAPS();
            if (HidNative.HidP_GetCaps(preparsed, ref caps) != HidNative.HIDP_STATUS_SUCCESS) return -1;
            if (caps.UsagePage != UP_VENDOR) { Logger.Log($"LOGI_NOT_VENDOR up=0x{caps.UsagePage:X4}"); return -1; }
            if (caps.OutputReportByteLength >= 20) { reportId = LONG_ID; reportLen = 20; }
            else                                   { reportId = SHORT_ID; reportLen = 7; }
        }
        finally { HidNative.HidD_FreePreparsedData(preparsed); }

        // Prefer BatteryStatus (0x1000, fn0 = % directly); fall back to UnifiedBattery (0x1004, fn1).
        int pct = ReadFeatureBattery(handle, reportId, reportLen, 0x1000, funcIndex: 0);
        if (pct < 0)
            pct = ReadFeatureBattery(handle, reportId, reportLen, 0x1004, funcIndex: 1);

        if (pct >= 0) Logger.Log($"LOGI_BATTERY_OK device={DeviceName} pct={pct}%");
        return pct;
    }

    // Resolves a HID++ 2.0 feature via Root (0x0000) GetFeature, then queries it for battery %.
    int ReadFeatureBattery(SafeFileHandle handle, byte reportId, int reportLen, ushort featureId, byte funcIndex)
    {
        var rootReq = NewRootRequest(reportId, reportLen, featureId);
        var rootResp = SendReceive(handle, rootReq, reportLen);
        if (rootResp is null) return -1;
        byte featureIndex = rootResp[4];
        if (featureIndex == 0) return -1; // feature absent on this device

        var req = NewFeatureRequest(reportId, reportLen, featureIndex, funcIndex);
        var resp = SendReceive(handle, req, reportLen);
        if (resp is null) return -1;

        int pct = resp[4]; // % at offset 4 for both 0x1000 GetBatteryLevelStatus and 0x1004 GetStatus
        return pct is >= 0 and <= 100 ? pct : -1;
    }

    // Root.GetFeature(featureId): feature index 0, function 0, and a software id this request
    // owns. The feature id travels in arg0/arg1 and is NOT echoed in the reply, so byte 3 is
    // the whole of what tells one Root lookup's answer from another's.
    internal static byte[] NewRootRequest(byte reportId, int len, ushort featureId) =>
        NewReport(reportId, len, featureIndex: 0x00, funcByte: NextSwId(),
            arg0: (byte)(featureId >> 8), arg1: (byte)(featureId & 0xFF));

    // Query the resolved feature: byte 3 = (funcIndex << 4) | swId.
    internal static byte[] NewFeatureRequest(byte reportId, int len, byte featureIndex, byte funcIndex) =>
        NewReport(reportId, len, featureIndex,
            funcByte: (byte)((funcIndex << 4) | NextSwId()), arg0: 0, arg1: 0);

    // Decides whether the frame that arrived on this handle is the answer to `req`, before
    // ReadFeatureBattery reads byte 4 as a Root feature index or as a battery percentage.
    // Internal and pure because everything around it in SendReceive needs a live HID handle,
    // and this rule is the part that can be proved without Logitech hardware.
    //
    // byte 3 is (funcIndex << 4) | swId and used to go uncompared while the comment over the
    // compare claimed it was being checked. It ties the frame to this request's function AND
    // to the software id that request was issued with, which is what makes it our reply rather
    // than another function's, another HID++ client's, the device's own pushed notification on
    // the feature index we just queried - a battery feature is exactly the kind that pushes
    // those - or our own earlier request whose answer arrived too late to be wanted.
    //
    // byte 1 is the HID++ device index. Our requests always address the device directly
    // (DEV_INDEX = 0xFF); a receiver or any other multiplexing interface carries frames for
    // every paired device on one report id, and such a frame only has to share our feature
    // index and our function|swId to be accepted - at which point byte 4 is a DIFFERENT
    // device's battery reported as this row's. Discovery excludes receivers only by a short
    // PID substring list, so any receiver model outside that list arrives here.
    //
    // 0xFF in byte 2 is a HID++ 2.0 error frame: its layout is [rid][devIndex][FF][failed
    // feature index][funcIndex<<4|swId][error code], so byte 4 - the byte both callers decode -
    // is the echoed function byte, which reads as a 1-15% battery. It is rejected as a VALUE,
    // not left to the byte-2 compare, because nothing rejects a Root reply that names feature
    // index 0xFF (only index 0 is treated as absent).
    //
    // `transferred` is checked against 5 rather than only against 0: a 1-4 byte transfer is a
    // complete, correctly matching header with the payload still missing, which leaves byte 4
    // at the buffer's zero and used to decode as a flat battery. Byte 4 is the first byte
    // either caller reads, so 5 bytes is the minimum decodable frame. A count larger than the
    // buffer is refused too - it cannot describe this read.
    internal static bool IsMatchingResponse(byte[] request, byte[] response, int transferred)
    {
        if (request is null || response is null) return false;
        if (request.Length < 4 || response.Length < 5) return false;
        if (transferred < 5 || transferred > response.Length) return false;
        if (response[2] == 0xFF) return false;
        return response[0] == request[0] && response[1] == request[1]
            && response[2] == request[2] && response[3] == request[3];
    }

    static byte[] NewReport(byte reportId, int len, byte featureIndex, byte funcByte, byte arg0, byte arg1)
    {
        var b = new byte[len];
        b[0] = reportId;
        b[1] = DEV_INDEX;
        b[2] = featureIndex;
        b[3] = funcByte;
        b[4] = arg0;
        b[5] = arg1;
        return b;
    }

    // Writes the HID++ request and waits (overlapped) for the matching response, reusing the
    // same event/wait helpers KeyboardBatteryDevice-era code uses for timed HID reads.
    static byte[]? SendReceive(SafeFileHandle handle, byte[] req, int reportLen)
    {
        if (!HidNative.HidD_SetOutputReport(handle, req, req.Length))
            return null;

        IntPtr evt = HidNative.CreateEvent(IntPtr.Zero, true, false, IntPtr.Zero);
        try
        {
            var buf = new byte[reportLen];
            var ov = new HidNative.OVERLAPPED { hEvent = evt };
            if (!HidNative.ReadFile(handle, buf, (uint)buf.Length, IntPtr.Zero, ref ov))
            {
                if ((uint)Marshal.GetLastWin32Error() != HidNative.ERROR_IO_PENDING) return null;
                if (HidNative.WaitForSingleObject(evt, TIMEOUT_MS) != HidNative.WAIT_OBJECT_0)
                {
                    HidNative.CancelIo(handle);
                    return null;
                }
            }
            if (!HidNative.GetOverlappedResult(handle, ref ov, out uint got, false))
                return null;

            return IsMatchingResponse(req, buf, (int)got) ? buf : null;
        }
        finally { HidNative.CloseHandle(evt); }
    }
}
