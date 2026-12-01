using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace SlimeGoals.App.Views;

/// <summary>
/// A roda do mouse rola a página, nunca muda um campo numérico. Com o campo em foco, o ButtonSpinner do NumericUpDown
/// girava o valor e engolia o evento: quem rolava a página com o cursor sobre o campo trocava o tempo sem perceber.
/// O giro fica suspenso só durante o evento da roda; as setas do teclado e os botões continuam girando.
/// </summary>
public static class NumericFieldWheel
{
    /// <summary>Marca o campo cujo giro foi suspenso por este evento, para devolver só o que foi tirado.</summary>
    private static readonly AttachedProperty<bool> SuspendedProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, bool>("WheelSuspended", typeof(NumericFieldWheel));

    private static bool _registered;

    /// <summary>Liga o comportamento para todos os NumericUpDown do app; chamar de novo não faz nada.</summary>
    public static void Register()
    {
        if (_registered)
            return;
        _registered = true;
        // Na descida, antes do ButtonSpinner (que fica dentro do campo); na subida, depois dele, mesmo já tratado.
        InputElement.PointerWheelChangedEvent.AddClassHandler<NumericUpDown>(Suspend, RoutingStrategies.Tunnel);
        InputElement.PointerWheelChangedEvent.AddClassHandler<NumericUpDown>(Restore, RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    private static void Suspend(NumericUpDown field, PointerWheelEventArgs e)
    {
        if (!field.AllowSpin)
            return;
        field.SetValue(SuspendedProperty, true);
        field.AllowSpin = false;
    }

    private static void Restore(NumericUpDown field, PointerWheelEventArgs e)
    {
        if (!field.GetValue(SuspendedProperty))
            return;
        field.ClearValue(SuspendedProperty);
        field.AllowSpin = true;
    }
}
