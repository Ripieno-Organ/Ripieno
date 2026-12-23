using System.Runtime.InteropServices;

namespace Ripieno.Player.Services;

/// <summary>
/// What a sound-card error means, in words, and whether it is worth trying again. WASAPI reports HRESULTs
/// (AUDCLNT_E_*) that NAudio throws as COMExceptions; an organist reads "the headset went away", not 0x88890004.
/// </summary>
internal static class AudioErrors
{
    public const int DeviceInvalidated = unchecked((int)0x88890004);
    public const int ServiceNotRunning = unchecked((int)0x88890006);
    public const int UnsupportedFormat = unchecked((int)0x88890008);
    public const int DeviceInUse = unchecked((int)0x8889000A);
    public const int EndpointCreateFailed = unchecked((int)0x8889000F);
    public const int BufferSizeNotAligned = unchecked((int)0x88890019);
    public const int BufferSizeError = unchecked((int)0x88890020);
    public const int ExclusiveModeNotAllowed = unchecked((int)0x8889000E);
    public const int ResourcesInvalidated = unchecked((int)0x88890026);
    public const int EndpointNotFound = unchecked((int)0x80070490);   // E_NOTFOUND: the device id no longer exists

    /// <summary>The HRESULT of the error, or 0 when it is not a COM error.</summary>
    public static int Code(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
            if (e is COMException com) return com.HResult;
        return ex.HResult is < 0 and not -2146233088 ? ex.HResult : 0;   // -2146233088 = a plain .NET exception
    }

    /// <summary>True when the device is gone (unplugged, disabled): go to another one at once.</summary>
    public static bool IsDeviceGone(Exception ex) => Code(ex) is EndpointNotFound;

    public static string Describe(Exception ex) => Code(ex) switch
    {
        DeviceInvalidated => L.T("il dispositivo audio è stato scollegato o riconfigurato da Windows (cuffia USB sospesa, preso da un'altra app)"),
        ServiceNotRunning => L.T("il servizio audio di Windows non è in esecuzione"),
        UnsupportedFormat => L.T("il dispositivo non accetta questa frequenza o questo formato"),
        DeviceInUse => L.T("il dispositivo è usato in esclusiva da un altro programma"),
        EndpointCreateFailed => L.T("Windows non è riuscito ad aprire il dispositivo"),
        BufferSizeNotAligned or BufferSizeError => L.T("il dispositivo non accetta questa dimensione di buffer"),
        ExclusiveModeNotAllowed => L.T("il modo esclusivo è disabilitato nelle proprietà del dispositivo in Windows"),
        ResourcesInvalidated => L.T("le risorse audio sono state invalidate (riavvio del servizio o cambio dispositivo)"),
        EndpointNotFound => L.T("il dispositivo audio non esiste più"),
        0 => ex.Message,
        var code => $"{ex.Message} (0x{code:X8})",
    };
}

/// <summary>The card stopped asking for sound with no error of its own (<see cref="Ripieno.Player.Engine.Sound.StallWatch"/>): reopened like an invalidated device.</summary>
internal sealed class AudioStalledException(string device, double seconds)
    : Exception(L.F("«{0}» non chiede più suono da {1:0} secondi (scollegato, o il driver si è fermato)", device, seconds));
