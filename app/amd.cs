using System; using System.Runtime.InteropServices; using System.Text.RegularExpressions;

public static class AmdGpu {
  const string Dll = "atiadlxx.dll";
  const int InfoSize = 1572, IndexAt = 4, NameAt = 280, PresentAt = 792;
  const int MaxSensors = 256, TempEdge = 8, ActivityGfx = 19, AsicPower = 23, BoardPower = 73;

  [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr Malloc(int size);
  static readonly Malloc alloc = size => Marshal.AllocHGlobal(size);
  [DllImport(Dll)] static extern int ADL2_Main_Control_Create(Malloc cb, int connectedOnly, out IntPtr ctx);
  [DllImport(Dll)] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr ctx, out int count);
  [DllImport(Dll)] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr ctx, IntPtr info, int size);
  [DllImport(Dll)] static extern int ADL2_New_QueryPMLogData_Get(IntPtr ctx, int adapter, IntPtr output);

  static IntPtr ctx = IntPtr.Zero;
  static int adapter = -1;

  public static bool IsDiscrete(string name) {
    return Regex.IsMatch(name ?? "", @"Radeon.*\b(RX|Pro W)\b", RegexOptions.IgnoreCase);
  }

  public static bool Open() {
    try {
      int count;
      if (ADL2_Main_Control_Create(alloc, 1, out ctx) != 0) return false;
      if (ADL2_Adapter_NumberOfAdapters_Get(ctx, out count) != 0 || count <= 0) return false;
      IntPtr buf = Marshal.AllocHGlobal(InfoSize * count);
      try {
        for (int i = 0; i < InfoSize * count; i++) Marshal.WriteByte(buf, i, 0);
        if (ADL2_Adapter_AdapterInfo_Get(ctx, buf, InfoSize * count) != 0) return false;
        for (int i = 0; i < count; i++) {
          IntPtr item = new IntPtr(buf.ToInt64() + i * InfoSize);
          string name = Marshal.PtrToStringAnsi(new IntPtr(item.ToInt64() + NameAt));
          if (Marshal.ReadInt32(item, PresentAt) != 0 && IsDiscrete(name)) { adapter = Marshal.ReadInt32(item, IndexAt); return true; }
        }
      } finally { Marshal.FreeHGlobal(buf); }
    } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
    return false;
  }

  public static double[] Read() {
    if (adapter < 0) return null;
    int size = 4 + MaxSensors * 8;
    IntPtr o = Marshal.AllocHGlobal(size);
    try {
      for (int i = 0; i < size; i += 4) Marshal.WriteInt32(o, i, 0);
      Marshal.WriteInt32(o, 0, size);
      if (ADL2_New_QueryPMLogData_Get(ctx, adapter, o) != 0) return null;
      int power = Sensor(o, BoardPower);
      if (power < 0) power = Sensor(o, AsicPower);
      if (power < 0) return null;
      return new double[] { power, Math.Max(0, Sensor(o, ActivityGfx)), Math.Max(0, Sensor(o, TempEdge)) };
    } finally { Marshal.FreeHGlobal(o); }
  }
  static int Sensor(IntPtr o, int id) {
    return Marshal.ReadInt32(o, 4 + id * 8) != 0 ? Marshal.ReadInt32(o, 8 + id * 8) : -1;
  }
}
