# Compiles an HLSL file to pixel-shader bytecode with d3dcompiler_47.dll (part of Windows; no SDK needed).
# Usage: powershell -File tools/compile_shader.ps1 Assets/Shaders/Lens.hlsl Assets/Shaders/Lens.ps
param([string]$Source, [string]$Output)
Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class D3D {
  [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] public static extern int D3DCompile(byte[] src, IntPtr len, string name, IntPtr defs, IntPtr inc, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);
  public static byte[] Blob(IntPtr blob) { IntPtr vt = Marshal.ReadIntPtr(blob); var getPtr = (GetPtr)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 3 * IntPtr.Size), typeof(GetPtr)); var getSize = (GetSize)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 4 * IntPtr.Size), typeof(GetSize)); var p = getPtr(blob); var n = (int)getSize(blob); var b = new byte[n]; Marshal.Copy(p, b, 0, n); return b; }
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetPtr(IntPtr self);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate UIntPtr GetSize(IntPtr self);
}
"@
$text = [IO.File]::ReadAllBytes((Resolve-Path $Source))
$code = [IntPtr]::Zero; $err = [IntPtr]::Zero
$hr = [D3D]::D3DCompile($text, [IntPtr]$text.Length, "Lens.hlsl", [IntPtr]::Zero, [IntPtr]::Zero, "main", "ps_2_0", 0x1000, 0, [ref]$code, [ref]$err)
if ($hr -ne 0) { if ($err -ne [IntPtr]::Zero) { [Text.Encoding]::ASCII.GetString([D3D]::Blob($err)) } ; throw "D3DCompile failed 0x$($hr.ToString('X'))" }
[IO.File]::WriteAllBytes($Output, [D3D]::Blob($code))
"{0} bytes" -f (Get-Item $Output).Length
