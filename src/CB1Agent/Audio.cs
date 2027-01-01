using System.Runtime.InteropServices;

namespace CB1Agent;

/// <summary>
/// Audio endpoints via Core Audio (documented) plus IPolicyConfig (undocumented, stable on
/// Windows 10) to change the default output device.
/// </summary>
internal static class Audio {
  public record Device(string Id, string Name);

  private enum EDataFlow { Render = 0, Capture = 1 }

  private enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

  private const uint DeviceStateActive = 1;
  private const uint ClsctxAll = 23;
  private const ushort VtLpwstr = 31;

  private const ushort WaveFormatFloat = 3;
  private const uint StreamAutoConvert = 0x80000000;
  private const uint StreamDefaultQuality = 0x08000000;
  private const int ToneRate = 48000;
  private const int ToneChannels = 2;

  private static readonly ERole[] AllRoles = {
    ERole.Console, ERole.Multimedia, ERole.Communications,
  };
  private static readonly ERole[] CaptureRoles = { ERole.Console, ERole.Communications };

  // PKEY_Device_FriendlyName.
  private static readonly Guid FriendlyNameFormat = new("a45c254e-df1c-4efd-8020-67d146a850e0");
  private const uint FriendlyNamePid = 14;

  /// <summary>Active output devices, sorted by name.</summary>
  public static List<Device> Outputs() {
    ThrowOnError(Enumerator().EnumAudioEndpoints(EDataFlow.Render, DeviceStateActive,
        out IMMDeviceCollection collection));
    collection.GetCount(out uint count);
    var list = new List<Device>();
    for (uint i = 0; i < count; i++) {
      collection.Item(i, out IMMDevice device);
      device.GetId(out string id);
      list.Add(new Device(id, FriendlyName(device)));
    }
    return list.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
  }

  /// <summary>
  /// Makes the previous/next output the default for all roles, considering only the outputs for
  /// which <paramref name="include"/> returns true. Returns the new output, or null.
  /// </summary>
  public static Device CycleOutput(int direction, Func<Device, bool> include) {
    List<Device> outputs = Outputs().Where(include).ToList();
    if (outputs.Count == 0) {
      return null;
    }
    string current = DefaultId(EDataFlow.Render, ERole.Multimedia);
    int index = outputs.FindIndex(o => o.Id == current);
    int count = outputs.Count;
    Device next = outputs[((index < 0 ? 0 : index + direction) % count + count) % count];
    var policy = (IPolicyConfig)new PolicyConfigCoClass();
    foreach (ERole role in AllRoles) {
      ThrowOnError(policy.SetDefaultEndpoint(next.Id, role));
    }
    return next;
  }

  /// <summary>Toggles mute on the default output. Returns true if it is now muted.</summary>
  public static bool ToggleOutputMute() {
    IAudioEndpointVolume volume = EndpointVolume(DefaultId(EDataFlow.Render, ERole.Multimedia));
    if (volume == null) {
      return false;
    }
    volume.GetMute(out bool muted);
    Guid context = Guid.Empty;
    volume.SetMute(!muted, ref context);
    return !muted;
  }

  /// <summary>Distinct ids of the default microphones (console and communications roles).</summary>
  public static List<string> DefaultMicIds() {
    return CaptureRoles.Select(role => DefaultId(EDataFlow.Capture, role))
        .Where(id => id != null)
        .Distinct()
        .ToList();
  }

  /// <summary>The mute flag and volume of an endpoint, or null if it cannot be opened.</summary>
  public static Endpoint OpenEndpoint(string id) {
    IAudioEndpointVolume volume = EndpointVolume(id);
    return volume == null ? null : new Endpoint(volume);
  }

  /// <summary>Mute flag and master volume (0..1) of one audio endpoint.</summary>
  public sealed class Endpoint {
    private readonly IAudioEndpointVolume _volume;

    internal Endpoint(IAudioEndpointVolume volume) {
      _volume = volume;
    }

    public bool Muted {
      get {
        ThrowOnError(_volume.GetMute(out bool muted));
        return muted;
      }
      set {
        Guid context = Guid.Empty;
        ThrowOnError(_volume.SetMute(value, ref context));
      }
    }

    public float Level {
      get {
        ThrowOnError(_volume.GetMasterVolumeLevelScalar(out float level));
        return level;
      }
      set {
        Guid context = Guid.Empty;
        ThrowOnError(_volume.SetMasterVolumeLevelScalar(Math.Clamp(value, 0f, 1f), ref context));
      }
    }
  }

  /// <summary>Id of the default output (multimedia role), or null.</summary>
  public static string DefaultOutputId() {
    return DefaultId(EDataFlow.Render, ERole.Multimedia);
  }

  /// <summary>
  /// Plays a sine tone on one output, mixed with whatever else is playing, and returns when it
  /// ends. The tone fades in and out so it does not click.
  /// </summary>
  public static void PlayTone(string id, double hz, double levelDb, TimeSpan length) {
    const int fadeFrames = ToneRate / 2;
    const long bufferTicks = TimeSpan.TicksPerSecond;
    double amplitude = Math.Pow(10, Math.Min(levelDb, 0) / 20);
    int totalFrames = (int)(length.TotalSeconds * ToneRate);

    ThrowOnError(Enumerator().GetDevice(id, out IMMDevice device));
    Guid clientIid = typeof(IAudioClient).GUID;
    ThrowOnError(device.Activate(ref clientIid, ClsctxAll, IntPtr.Zero, out object instance));
    var client = (IAudioClient)instance;
    object service = null;
    try {
      var format = new WaveFormat {
        Tag = WaveFormatFloat,
        Channels = ToneChannels,
        SampleRate = ToneRate,
        BytesPerSecond = ToneRate * ToneChannels * sizeof(float),
        BlockAlign = ToneChannels * sizeof(float),
        BitsPerSample = 8 * sizeof(float),
      };
      ThrowOnError(client.Initialize(0, StreamAutoConvert | StreamDefaultQuality, bufferTicks, 0,
          ref format, IntPtr.Zero));
      ThrowOnError(client.GetBufferSize(out uint bufferFrames));
      Guid renderIid = typeof(IAudioRenderClient).GUID;
      ThrowOnError(client.GetService(ref renderIid, out service));
      var render = (IAudioRenderClient)service;

      int written = 0;
      bool started = false;
      while (true) {
        ThrowOnError(client.GetCurrentPadding(out uint queued));
        int frames = Math.Min((int)(bufferFrames - queued), totalFrames - written);
        if (frames > 0) {
          var samples = new float[frames * ToneChannels];
          for (int i = 0; i < frames; i++) {
            int frame = written + i;
            double fade = Math.Min(1.0, Math.Min(frame, totalFrames - frame) / (double)fadeFrames);
            var sample = (float)(amplitude * fade * Math.Sin(2 * Math.PI * hz * frame / ToneRate));
            Array.Fill(samples, sample, i * ToneChannels, ToneChannels);
          }
          ThrowOnError(render.GetBuffer((uint)frames, out IntPtr buffer));
          Marshal.Copy(samples, 0, buffer, samples.Length);
          ThrowOnError(render.ReleaseBuffer((uint)frames, 0));
          written += frames;
        } else if (queued == 0) {
          break;
        }
        if (!started) {
          ThrowOnError(client.Start());
          started = true;
        }
        Thread.Sleep(100);
      }
      client.Stop();
    } finally {
      // Close the stream now: an open one could keep the PC from sleeping.
      if (service != null) {
        Marshal.ReleaseComObject(service);
      }
      Marshal.ReleaseComObject(client);
    }
  }

  private static IMMDeviceEnumerator Enumerator() {
    return (IMMDeviceEnumerator)new MMDeviceEnumeratorCoClass();
  }

  private static string DefaultId(EDataFlow flow, ERole role) {
    if (Enumerator().GetDefaultAudioEndpoint(flow, role, out IMMDevice device) != 0) {
      return null;
    }
    device.GetId(out string id);
    return id;
  }

  private static IAudioEndpointVolume EndpointVolume(string id) {
    if (id == null || Enumerator().GetDevice(id, out IMMDevice device) != 0) {
      return null;
    }
    Guid iid = typeof(IAudioEndpointVolume).GUID;
    return device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object volume) == 0
        ? (IAudioEndpointVolume)volume
        : null;
  }

  private static string FriendlyName(IMMDevice device) {
    if (device.OpenPropertyStore(0, out IPropertyStore store) != 0) {
      return "?";
    }
    var key = new PropertyKey { FormatId = FriendlyNameFormat, PropertyId = FriendlyNamePid };
    if (store.GetValue(ref key, out PropVariant value) != 0) {
      return "?";
    }
    try {
      return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) : "?";
    } finally {
      PropVariantClear(ref value);
    }
  }

  private static void ThrowOnError(int hresult) {
    if (hresult != 0) {
      Marshal.ThrowExceptionForHR(hresult);
    }
  }

  // ------------------------------------------------------------------ COM

  [DllImport("ole32.dll")]
  private static extern int PropVariantClear(ref PropVariant value);

  [StructLayout(LayoutKind.Sequential)]
  private struct PropertyKey {
    public Guid FormatId;
    public uint PropertyId;
  }

  [StructLayout(LayoutKind.Explicit, Size = 24)]
  private struct PropVariant {
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public IntPtr Pointer;
  }

  [StructLayout(LayoutKind.Sequential, Pack = 2)]
  private struct WaveFormat {
    public ushort Tag;
    public ushort Channels;
    public uint SampleRate;
    public uint BytesPerSecond;
    public ushort BlockAlign;
    public ushort BitsPerSample;
    public ushort ExtraSize;
  }

  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
  private class MMDeviceEnumeratorCoClass { }

  [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
  private class PolicyConfigCoClass { }

  [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDeviceEnumerator {
    [PreserveSig]
    int EnumAudioEndpoints(EDataFlow flow, uint stateMask, out IMMDeviceCollection devices);
    [PreserveSig]
    int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
    [PreserveSig]
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
  }

  [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDeviceCollection {
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
  }

  [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDevice {
    [PreserveSig]
    int Activate(ref Guid iid, uint context, IntPtr parameters,
        [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out uint state);
  }

  [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IPropertyStore {
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
  }

  // Methods are declared in vtable order; unused ones only reserve their slot.
  [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  internal interface IAudioEndpointVolume {
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float db);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, ref Guid context);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
  }

  // Also in vtable order.
  [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioClient {
    [PreserveSig]
    int Initialize(int shareMode, uint flags, long bufferTicks, long periodTicks,
        ref WaveFormat format, IntPtr session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long ticks);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long defaultTicks, out long minimumTicks);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig]
    int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
  }

  [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioRenderClient {
    [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
  }

  [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IPolicyConfig {
    [PreserveSig] int GetMixFormat(string id, IntPtr format);
    [PreserveSig] int GetDeviceFormat(string id, int isDefault, IntPtr format);
    [PreserveSig] int ResetDeviceFormat(string id);
    [PreserveSig] int SetDeviceFormat(string id, IntPtr endpointFormat, IntPtr mixFormat);
    [PreserveSig] int GetProcessingPeriod(string id, int isDefault, IntPtr def, IntPtr min);
    [PreserveSig] int SetProcessingPeriod(string id, IntPtr period);
    [PreserveSig] int GetShareMode(string id, IntPtr mode);
    [PreserveSig] int SetShareMode(string id, IntPtr mode);
    [PreserveSig] int GetPropertyValue(string id, IntPtr key, IntPtr value);
    [PreserveSig] int SetPropertyValue(string id, IntPtr key, IntPtr value);
    [PreserveSig]
    int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
    [PreserveSig] int SetEndpointVisibility(string id, int visible);
  }
}
