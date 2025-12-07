using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Reloaded.Hooks.Definitions;
// ReSharper disable InconsistentNaming

namespace MVGL.FileLoader.Reloaded;

public unsafe class MvglModLoader
{
    
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(
        SafeFileHandle hFile,
        IntPtr lpBuffer,
        int nNumberOfBytesToRead,
        out int lpNumberOfBytesRead,
        IntPtr lpOverlapped);

    // Digimon Story Time Stranger, The Hundred Line
    private delegate byte PackFileResource_ReadFileV1(nint filePath, nint buffer, uint size);
    private IHook<PackFileResource_ReadFileV1>? _readFileV1;
    
    // Digimon Story Cyber Sleuth
    private delegate byte PackFileResource_ReadFileV2(nint param_1, nint filePath, nint buffer, uint length, uint param_5);
    private IHook<PackFileResource_ReadFileV2>? _readFileV2;

    // Digimon Story Time Stranger, Digimon Story Cyber Sleuth (same sig sans last 2 params)
    private delegate nint PackFileResource_GetFileSizeV1(nint param_1, nint filePath, long* outSize, nint param_4, int param_5);
    private IHook<PackFileResource_GetFileSizeV1>? _getFileSizeV1;
    
    // The Hundred Line
    private delegate nint PackFileResource_GetFileSizeV2(nint filePath, long* outSize);
    private IHook<PackFileResource_GetFileSizeV2>? _getFileSizeV2;
    
    private readonly MvglModRegistry _registry;
    private readonly ConcurrentDictionary<string, long> _fileSizes = [];
    
    public MvglModLoader(MvglModRegistry registry)
    {
        _registry = registry;
        
        Project.Scans.AddScanHook("PackFileResource_GetFileSize", (result, hooks) =>
        {
            Project.Inis.TryGetSetting<int>("settings", "PackFileResource_GetFileSize_Version", "Hooks",
                out var version);
            
            switch (version)
            {
                case 2:
                    _getFileSizeV2 = hooks.CreateHook<PackFileResource_GetFileSizeV2>(GetFileSizeV2Impl, result).Activate();
                    break;
                    
                default:
                    _getFileSizeV1 = hooks.CreateHook<PackFileResource_GetFileSizeV1>(GetFileSizeV1Impl, result).Activate();
                    break;
            }
        });
        
        Project.Scans.AddScanHook("PackFileResource_ReadFile", (result, hooks) =>
        {
            Project.Inis.TryGetSetting<int>("settings", "PackFileResource_ReadFile_Version", "Hooks",
                out var version);
            
            switch (version)
            {
                case 2:
                    _readFileV2 = hooks.CreateHook<PackFileResource_ReadFileV2>((param1, filePath, buffer, size, param5)
                        => TryReadFile(Marshal.PtrToStringAnsi(filePath)!, buffer, size) ? (byte)1 : _readFileV2!.OriginalFunction(param1, filePath, buffer, size, param5), result).Activate();
                    break;
                    
                default:
                    _readFileV1 = hooks.CreateHook<PackFileResource_ReadFileV1>((filePath, buffer, size)
                        => TryReadFile(Marshal.PtrToStringAnsi(filePath)!, buffer, size) ? (byte)1 : _readFileV1!.OriginalFunction(filePath, buffer, size), result).Activate();
                    break;
            }
        });
    }

    private bool TryReadFile(string filePath, nint buffer, uint size)
    {
        filePath = filePath.Replace('/', '\\');
        if (Mod.Config.DevMode)
        {
            Log.Information($"{nameof(TryReadFile)} || File: {filePath}");
        }

        if (!_registry.TryGetFile(filePath, out var modFile)) return false;
        
        Log.Debug($"{nameof(TryReadFile)} || Replacing: {filePath}\nFile: {modFile}");
        
        var modSize = GetFileSize(modFile);
        if (size != modSize)
        {
            Log.Warning($"{nameof(TryReadFile)} || Incorrect size. Expected: {modSize}, Actual: {size}");
        }

        using var fs = new FileStream(modFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (ReadFile(fs.SafeFileHandle, buffer, (int)GetFileSize(modFile), out _, nint.Zero))
        {
            return true;
        }

        var error = new Win32Exception(Marshal.GetLastWin32Error());
        Log.Error(error, $"ReadFile failed.\nFile: {modFile}");

        return false;
    }

    private nint GetFileSizeV1Impl(nint param_1, nint filePath, long* outSize, nint param_4, int param_5) => TrySetFileSize(filePath, outSize) ? 1 : _getFileSizeV1!.OriginalFunction(param_1, filePath, outSize, param_4, param_5);

    private nint GetFileSizeV2Impl(nint filePath, long* outSize) => TrySetFileSize(filePath, outSize) ? 1 : _getFileSizeV2!.OriginalFunction(filePath, outSize);

    private bool TrySetFileSize(nint filePath, long* outSize)
    {
        var filePathStr = Marshal.PtrToStringAnsi(filePath)!.Replace('/', '\\');
        if (_registry.TryGetFile(filePathStr, out var modFile))
        {
            *outSize = GetFileSize(modFile);
            return true;
        }

        return false;
    }
    
    private long GetFileSize(string file)
    {
        if (_fileSizes.TryGetValue(file, out var prev)) return prev;
        _fileSizes[file] = new FileInfo(file).Length;
        return _fileSizes[file];
    }
}