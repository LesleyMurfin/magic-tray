// SPDX-License-Identifier: MIT
using MagicMouseTray;
using Xunit;

namespace MagicMouseTray.Tests;

public class LogitechBatteryDeviceTests
{
    // The request LogitechBatteryDevice builds: [rid][0xFF deviceIndex][featureIndex]
    // [(funcIndex << 4) | swId][arg0][arg1]. Short report = 7 bytes, long = 20.
    static byte[] Request(byte rid = 0x10, byte featureIndex = 0x06, byte funcByte = 0x05, int len = 7)
    {
        var b = new byte[len];
        b[0] = rid; b[1] = 0xFF; b[2] = featureIndex; b[3] = funcByte;
        return b;
    }

    // A frame off the wire. `transferred` bytes are real; the rest stay zero, which is what a
    // truncated transfer leaves behind in the buffer SendReceive allocated. devIndex is byte 1,
    // the HID++ device index: 0xFF is the direct-connect value every request carries, and
    // anything else is a frame addressed to another paired device.
    static byte[] Frame(byte rid, byte featureIndex, byte funcByte, byte payload,
                        byte devIndex = 0xFF, int transferred = 7, int len = 7)
    {
        var b = new byte[len];
        byte[] full = [rid, devIndex, featureIndex, funcByte, payload, 0x00, 0x00];
        for (int i = 0; i < transferred && i < len && i < full.Length; i++) b[i] = full[i];
        return b;
    }

    // The accept case: our report id, our device index, our feature index, our function+swId,
    // full transfer.
    [Fact]
    public void IsMatchingResponse_SameRidDeviceFeatureIndexAndSwId_Matches()
    {
        Assert.True(LogitechBatteryDevice.IsMatchingResponse(
            Request(), Frame(0x10, 0x06, 0x05, payload: 55), 7));
    }

    // byte 3 is (funcIndex << 4) | swId and is the only thing separating OUR reply from another
    // function's reply, another client's, or an unsolicited HID++ notification on the same
    // feature - a battery feature pushes events on the index we just queried. Accepting one of
    // those decodes a stranger's byte 4 as a percentage. The rid and feature-index rows keep the
    // two comparisons that were already there from being dropped.
    [Theory]
    [InlineData(0x11, 0x06, 0x05)] // long-report frame answering a short-report request
    [InlineData(0x10, 0x07, 0x05)] // another feature's reply
    [InlineData(0x10, 0x06, 0x15)] // same feature, function 1 instead of function 0
    [InlineData(0x10, 0x06, 0x06)] // our function, a different software id (not our request)
    public void IsMatchingResponse_DifferingRidFeatureIndexOrSwId_Rejected(
        byte rid, byte featureIndex, byte funcByte)
    {
        Assert.False(LogitechBatteryDevice.IsMatchingResponse(
            Request(), Frame(rid, featureIndex, funcByte, payload: 55), 7));
    }

    // byte 1 is the HID++ device index. Our requests are direct-connect (0xFF), but a receiver
    // or any other multiplexing interface carries frames for every paired device on one report
    // id, and discovery only excludes receivers by a short PID substring list. Such a frame
    // shares our report id, our feature index and our function|swId, so byte 1 is the only thing
    // left between it and a DIFFERENT device's battery being reported as this row's.
    [Theory]
    [InlineData((byte)0x01)] // first device paired to a receiver
    [InlineData((byte)0x02)] // second device paired to the same receiver
    [InlineData((byte)0xFE)] // any other index the interface multiplexes
    public void IsMatchingResponse_OtherPairedDevicesIndex_Rejected(byte devIndex)
    {
        Assert.False(LogitechBatteryDevice.IsMatchingResponse(
            Request(), Frame(0x10, 0x06, 0x05, payload: 55, devIndex: devIndex), 7));

        // The same frame with our own index is accepted, so the row proves this compare and not
        // some other rejection.
        Assert.True(LogitechBatteryDevice.IsMatchingResponse(
            Request(), Frame(0x10, 0x06, 0x05, payload: 55, devIndex: 0xFF), 7));
    }

    // A HID++ 2.0 error frame carries 0xFF in the feature-index byte, the failed feature in byte
    // 3 and the error code in byte 5 - so its byte 4 is the echoed function+swId byte, which
    // decodes as a single-digit battery. 0xFF has to be rejected as a value, not just as a
    // mismatch: a device whose Root reply named feature index 0xFF (nothing rejects that - only
    // index 0 is treated as absent) could otherwise match its own error frames.
    [Fact]
    public void IsMatchingResponse_Hidpp20ErrorReply_Rejected()
    {
        Assert.False(LogitechBatteryDevice.IsMatchingResponse(
            Request(), Frame(0x10, 0xFF, 0x06, payload: 0x05), 7));

        Assert.False(LogitechBatteryDevice.IsMatchingResponse(
            Request(featureIndex: 0xFF), Frame(0x10, 0xFF, 0x05, payload: 0x09), 7));
    }

    // Only `got == 0` used to be checked, so a 4-byte transfer - a complete, correctly matching
    // HID++ header with the payload missing - left byte 4 at the buffer's zero and was decoded
    // as battery 0. A truncated transfer is not a zero battery; it is not an answer at all. Byte
    // 4 is the first byte either caller reads, so 5 is the minimum decodable frame and 4 is the
    // boundary that must flip.
    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(7, true)]
    [InlineData(8, false)] // a count larger than the buffer cannot describe this read
    public void IsMatchingResponse_TruncatedOrOversizedTransfer_Rejected(int transferred, bool expected)
    {
        Assert.Equal(expected, LogitechBatteryDevice.IsMatchingResponse(
            Request(), Frame(0x10, 0x06, 0x05, payload: 55, transferred: 7), transferred));
    }

    // B3. GetBatteryPercent does two Root lookups on one open handle - 0x1000, then 0x1004 when
    // the first answered negative - and Root.GetFeature echoes neither the feature id it was
    // asked for nor anything else that tells the two apart. With a fixed software id every byte
    // IsMatchingResponse compares was identical between them, so a device that was asleep when
    // the first lookup timed out, and pushed its reply afterwards, had that frame accepted as
    // the answer to the second: byte 4 then carried the Root feature INDEX of 0x1000, a small
    // number inside 1..100, and the tray reported a single-digit battery on a full device.
    // Cancelling the read does not flush the input ring, so the frame really is waiting there.
    //
    // Rotating the id per request is the fix, and this is the property it has to have: the two
    // Root requests differ in byte 3, and the stale reply matches only the request it was for.
    [Fact]
    public void RootRequests_RotateTheirSoftwareId_SoAStaleReplyMatchesOnlyItsOwnRequest()
    {
        var first = LogitechBatteryDevice.NewRootRequest(0x10, 7, 0x1000);
        var second = LogitechBatteryDevice.NewRootRequest(0x10, 7, 0x1004);

        Assert.NotEqual(first[3], second[3]);

        // The late answer to the first lookup: the four compared bytes are that request's own,
        // and byte 4 is the feature index Root resolved 0x1000 to.
        var late = Frame(first[0], first[2], first[3], payload: 0x04);

        Assert.True(LogitechBatteryDevice.IsMatchingResponse(first, late, 7));
        Assert.False(LogitechBatteryDevice.IsMatchingResponse(second, late, 7));
    }

    // Both request builders draw from the same rotation, and neither may ever issue 0: HID++
    // reserves software id 0 for device-initiated notifications, which is exactly the traffic
    // byte 3 exists to refuse, so a request carrying it could be answered by the device's own
    // events. The feature query's high nibble is its function index and is masked off here.
    [Fact]
    public void EveryRequest_CarriesARotatingNonReservedSoftwareId()
    {
        var seen = new HashSet<int>();
        for (int i = 0; i < 64; i++)
        {
            int root = LogitechBatteryDevice.NewRootRequest(0x10, 7, 0x1000)[3] & 0x0F;
            int query = LogitechBatteryDevice.NewFeatureRequest(0x10, 7, 0x06, 1)[3] & 0x0F;
            Assert.NotEqual(0, root);
            Assert.NotEqual(0, query);
            seen.Add(root);
            seen.Add(query);
        }

        // Rotating, not fixed: 64 consecutive requests cannot all land on one id.
        Assert.True(seen.Count > 1);
    }
}
