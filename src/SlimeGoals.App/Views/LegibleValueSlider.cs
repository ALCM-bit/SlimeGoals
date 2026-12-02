using Avalonia;
using Avalonia.Controls.Primitives;
using SlimeGoals.App.Converters;

namespace SlimeGoals.App.Views;

/// <summary>
/// O brilho da roda de cores, que para no mínimo legível (<see cref="GoalColorTones.MinValue"/>). O <c>ColorSlider</c>
/// volta <c>Minimum</c> a 0 a cada cor, e no zero a cor vira preto, que não tem matiz: o clareamento devolvia um cinza e
/// a roda voltava ao centro. O piso fica na coerção do valor, antes de o controle montar a cor.
/// </summary>
public sealed class LegibleValueSlider : ColorSlider
{
    static LegibleValueSlider() =>
        ValueProperty.OverrideMetadata<LegibleValueSlider>(new StyledPropertyMetadata<double>(
            coerce: (slider, value) => Math.Clamp(value, GoalColorTones.MinValue * 100, Math.Max(
                GoalColorTones.MinValue * 100, ((LegibleValueSlider)slider).Maximum))));

    protected override Type StyleKeyOverride => typeof(ColorSlider);
}
