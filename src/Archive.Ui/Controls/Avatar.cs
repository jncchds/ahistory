using Archive.Presentation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Archive.Ui.Controls;

/// <summary>
/// A circle with someone's initials, coloured from their name.
/// </summary>
/// <remarks>
/// There are no profile pictures in a Telegram export, so this is what a conversation list has to
/// be scannable by. The colour is derived from the name rather than assigned, which means the same
/// person is the same colour every time the app opens — that consistency is the whole point, and
/// it is why a random colour per session would be worse than none.
/// </remarks>
public sealed class Avatar : TemplatedControl
{
    public static readonly StyledProperty<string?> DisplayNameProperty =
        AvaloniaProperty.Register<Avatar, string?>(nameof(DisplayName));

    public static readonly StyledProperty<string> InitialsProperty =
        AvaloniaProperty.Register<Avatar, string>(nameof(Initials), string.Empty);

    public static readonly StyledProperty<IBrush?> CircleBrushProperty =
        AvaloniaProperty.Register<Avatar, IBrush?>(nameof(CircleBrush));

    static Avatar() =>
        DisplayNameProperty.Changed.AddClassHandler<Avatar>((avatar, _) => avatar.Rebuild());

    public string? DisplayName
    {
        get => GetValue(DisplayNameProperty);
        set => SetValue(DisplayNameProperty, value);
    }

    public string Initials
    {
        get => GetValue(InitialsProperty);
        private set => SetValue(InitialsProperty, value);
    }

    public IBrush? CircleBrush
    {
        get => GetValue(CircleBrushProperty);
        private set => SetValue(CircleBrushProperty, value);
    }

    private void Rebuild()
    {
        var name = DisplayName;

        Initials = AvatarLook.InitialsOf(name);
        CircleBrush = BrushFor(name);
    }

    private IBrush? BrushFor(string? name)
    {
        var index = AvatarLook.ColourOf(name);

        return this.FindResource($"Avatar{index}") as IBrush;
    }
}
