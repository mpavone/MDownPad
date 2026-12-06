using MDownPad.Core.Text;

namespace MDownPad.App.Views.Dialogs;

/// <summary>One entry of <see cref="EncodingDialog"/>.</summary>
public sealed record EncodingChoice(TextEncodingKind Kind, string Name);
