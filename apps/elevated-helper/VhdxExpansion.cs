using System.Diagnostics;
using System.Text.Json;

namespace MemoryExpand.ElevatedHelper;

public interface IVhdxExpander
{
    void Expand(PagefileTarget target, int expansionMiB);
}

public sealed class WindowsVhdxExpander : IVhdxExpander
{
    public void Expand(PagefileTarget target, int expansionMiB)
    {
        if (expansionMiB <= 0)
        {
            return;
        }

        var attachment = ProbeAttachment(target.DriveLetter);
        if (attachment.HostFreeMiB < expansionMiB)
        {
            throw new PagefileConfigurationException("The VHDX host volume does not have enough free space.");
        }

        var newVirtualSizeMiB = checked(attachment.VirtualSizeMiB + expansionMiB);
        var diskPartScript = string.Join(Environment.NewLine,
        [
            $"select vdisk file=\"{attachment.Path}\"",
            $"expand vdisk maximum={newVirtualSizeMiB}",
            $"select disk {attachment.DiskNumber}",
            $"select partition {attachment.PartitionNumber}",
            "extend",
            "exit"
        ]);
        var output = RunProcess("diskpart.exe", [], diskPartScript);
        if (output.ExitCode != 0 || output.StandardOutput.Contains("DiskPart has encountered an error", StringComparison.OrdinalIgnoreCase))
        {
            throw new PagefileConfigurationException("Windows could not expand the selected VHDX and NTFS partition.");
        }
    }

    private static VhdxAttachment ProbeAttachment(string driveLetter)
    {
        if (driveLetter.Length != 1 || !char.IsAsciiLetter(driveLetter[0]))
        {
            throw new PagefileConfigurationException("The VHDX target drive is invalid.");
        }

        var drive = char.ToUpperInvariant(driveLetter[0]);
        var script = $$"""
$partition = Get-Partition -DriveLetter '{{drive}}' -ErrorAction Stop
$disk = Get-Disk -Number $partition.DiskNumber -ErrorAction Stop
$image = Get-DiskImage -DevicePath ("\\.\PHYSICALDRIVE" + $disk.Number) -ErrorAction Stop
if (-not $image.ImagePath -or -not $image.ImagePath.EndsWith('.vhdx', [StringComparison]::OrdinalIgnoreCase)) { throw 'The target is not an attached VHDX.' }
$hostDrive = (Split-Path -Qualifier $image.ImagePath).TrimEnd(':')
$host = Get-PSDrive -Name $hostDrive -ErrorAction Stop
[PSCustomObject]@{ path=[string]$image.ImagePath; diskNumber=[int]$disk.Number; partitionNumber=[int]$partition.PartitionNumber; virtualSizeMiB=[UInt64]($image.Size / 1MB); hostFreeMiB=[UInt64]($host.Free / 1MB) } | ConvertTo-Json -Compress
""";
        var result = RunProcess("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], null);
        if (result.ExitCode != 0)
        {
            throw new PagefileConfigurationException("Windows could not inspect the mounted VHDX.");
        }
        try
        {
            return JsonSerializer.Deserialize<VhdxAttachment>(result.StandardOutput, JsonDefaults.Options)
                ?? throw new PagefileConfigurationException("Windows returned an invalid VHDX attachment record.");
        }
        catch (JsonException)
        {
            throw new PagefileConfigurationException("Windows returned an invalid VHDX attachment record.");
        }
    }

    private static ProcessOutput RunProcess(string fileName, IEnumerable<string> arguments, string? standardInput)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var process = Process.Start(startInfo)
            ?? throw new PagefileConfigurationException($"Windows could not start {fileName}.");
        if (standardInput is not null)
        {
            process.StandardInput.Write(standardInput);
            process.StandardInput.Close();
        }
        var stdout = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new ProcessOutput(process.ExitCode, stdout);
    }

    private sealed record ProcessOutput(int ExitCode, string StandardOutput);

    private sealed record VhdxAttachment(
        string Path,
        int DiskNumber,
        int PartitionNumber,
        int VirtualSizeMiB,
        int HostFreeMiB);
}
