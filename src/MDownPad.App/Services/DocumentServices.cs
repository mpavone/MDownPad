using MDownPad.Core.Files;

namespace MDownPad.App.Services;

/// <summary>
/// What a <see cref="ViewModels.DocumentViewModel"/> needs from its host. <paramref name="Dispatch"/> must
/// queue the action on the UI thread without waiting for it (in production: Dispatcher.UIThread.Post).
/// </summary>
public sealed record DocumentServices(
    DocumentFileService Files,
    IDialogService Dialogs,
    TimeSpan SettleDelay,
    Action<Action> Dispatch);
