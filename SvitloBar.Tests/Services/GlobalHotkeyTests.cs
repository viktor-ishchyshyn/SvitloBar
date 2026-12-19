using System.Windows.Threading;
using SvitloBar.Core.Models;
using SvitloBar.Services;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.Tests.Services;

public sealed class GlobalHotkeyTests
{
    [Fact]
    public void Saving_RegistersOnlyOnSaveAndLeavesSettingsOpenOnConflict()
    {
        var settings = AppSettings.CreateDefault();
        AppSettings? saved = null;
        int attempts = 0, closes = 0;
        var vm = new SettingsViewModel(settings, null, value => saved = value, tryApplyShortcut: shortcut =>
        {
            attempts++;
            return !shortcut.Enabled || shortcut.Key != "S";
        });
        vm.CloseRequested += (_, _) => closes++;
        Assert.False(vm.ShortcutEnabled);
        vm.ShortcutEnabled = true;
        Assert.Equal(0, attempts);
        vm.SaveCommand.Execute(null);
        Assert.Null(saved);
        Assert.Equal(0, closes);
        Assert.True(vm.ShortcutUnavailable);
        Assert.True(vm.HasUnsavedChanges);
        vm.ShortcutModifiers = FlyoutShortcut.ControlAltShift;
        vm.ShortcutKey = "L";
        Assert.False(vm.ShortcutUnavailable);
        vm.SaveCommand.Execute(null);
        Assert.Equal(1, closes);
        Assert.Equal(2, attempts);
        Assert.True(saved!.Shortcut.Enabled);
        Assert.Equal("L", saved.Shortcut.Key);
        Assert.False(vm.HasUnsavedChanges);
        Assert.False(settings.Shortcut.Enabled);
    }

    [Fact]
    public async Task WindowsRegistration_RejectsConflictsRetainsOriginalAndReleasesOnDisableOrExit()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var first = new GlobalHotkeyService(() => { });
                using var second = new GlobalHotkeyService(() => { });
                using var third = new GlobalHotkeyService(() => { });
                var choices = Enumerable.Range('A', 26).Reverse().Select(key => new FlyoutShortcut
                {
                    Enabled = true, Modifiers = FlyoutShortcut.ControlAltShift, Key = ((char)key).ToString()
                });
                var original = choices.First(first.TryApply);
                var other = choices.First(second.TryApply);
                Assert.NotEqual(original, other);
                Assert.False(first.TryApply(other));
                Assert.False(third.TryApply(original));
                Assert.True(first.TryApply(original));
                Assert.True(second.TryApply(new FlyoutShortcut()));
                Assert.True(first.TryApply(other));
                Assert.True(third.TryApply(original));
                first.Dispose();
                Assert.True(second.TryApply(other));
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
