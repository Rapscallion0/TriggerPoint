using System;
using System.Xml.Linq;
using TriggerPoint.Core.Models;
using TriggerPoint.Infrastructure.Services;
using Xunit;

namespace TriggerPoint.Tests;

public class StartupAndLatencyTests
{
    private sealed class CountingContextFilterService : ContextFilterService
    {
        public int ProcessLookupCount { get; private set; }
        public int HandleLookupCount { get; private set; }

        public override string? GetForegroundProcessName()
        {
            ProcessLookupCount++;
            return "notepad.exe";
        }

        public override IntPtr GetForegroundWindowHandle()
        {
            HandleLookupCount++;
            return new IntPtr(12345);
        }
    }

    [Fact]
    public void BuildScheduledTaskXml_DisablesBatteryRestrictionsAndExecutionTimeLimit()
    {
        const string exePath = @"C:\Program Files\TriggerPoint\TriggerPoint.exe";
        const string args = "--autostart --minimized";
        const string sid = "S-1-5-21-1000-2000-3000-1009";

        string xml = StartupRegistrationService.BuildScheduledTaskXml(exePath, args, sid);

        Assert.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", xml);
        Assert.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", xml);
        Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", xml);
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
        Assert.Contains($"<UserId>{sid}</UserId>", xml);

        var doc = XDocument.Parse(xml);
        Assert.NotNull(doc.Root);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal($"\"{exePath}\"", doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal(args, doc.Descendants(ns + "Arguments").Single().Value);
    }

    [Fact]
    public void ScheduledTaskNeedsRepair_DetectsBatteryAndTimeoutDefaults()
    {
        const string exePath = @"C:\Program Files\TriggerPoint\TriggerPoint.exe";
        const string args = "--autostart --minimized";

        const string brokenLegacyXml = @"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Settings>
    <DisallowStartIfOnBatteries>true</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>true</StopIfGoingOnBatteries>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>""C:\Program Files\TriggerPoint\TriggerPoint.exe""</Command>
      <Arguments>--autostart --minimized</Arguments>
    </Exec>
  </Actions>
</Task>";

        Assert.True(StartupRegistrationService.ScheduledTaskNeedsRepair(brokenLegacyXml, exePath, args));
        Assert.True(StartupRegistrationService.ScheduledTaskNeedsRepair(null, exePath, args));

        string validXml = StartupRegistrationService.BuildScheduledTaskXml(exePath, args, "S-1-5-21-1-2-3-1000");
        Assert.False(StartupRegistrationService.ScheduledTaskNeedsRepair(validXml, exePath, args));
        Assert.True(StartupRegistrationService.ScheduledTaskNeedsRepair(validXml, @"D:\Other\TriggerPoint.exe", args));
    }

    [Fact]
    public void ContextFilterService_EmptyContextFilter_SkipsForegroundProcessLookup()
    {
        var service = new CountingContextFilterService();
        var item = new TriggerItem
        {
            Name = "Unfiltered Action",
            ContextFilter = new ContextFilter()
        };

        bool allowed = service.ShouldExecute(item);

        Assert.True(allowed);
        Assert.Equal(0, service.ProcessLookupCount);
        Assert.Equal(0, service.HandleLookupCount);
    }

    [Theory]
    [InlineData("https://www.google.com")]
    [InlineData("http://localhost:5000")]
    [InlineData("mailto:user@example.com")]
    [InlineData("ms-settings:display")]
    [InlineData("Action Manager")]
    [InlineData("Restart as Administrator elevate uac admin reboot")]
    public void Win32IconService_UrlsAndVirtualCommands_ShortCircuitImmediately(string command)
    {
        Assert.True(Win32IconService.ShouldSkipIconResolution(command));
        Assert.Null(Win32IconService.GetIconFromCommand(command));
    }

    [Theory]
    [InlineData(@"C:\Program Files\TriggerPoint\TriggerPoint.exe")]
    [InlineData("notepad.exe")]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --arg")]
    public void Win32IconService_ValidExecutableTargets_AreNotSkipped(string command)
    {
        Assert.False(Win32IconService.ShouldSkipIconResolution(command));
    }
}
