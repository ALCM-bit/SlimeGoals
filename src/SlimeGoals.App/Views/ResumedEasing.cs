using Avalonia.Animation.Easings;

namespace SlimeGoals.App.Views;

/// <summary>
/// O resto de uma curva já começada: a animação retomada em <paramref name="resumedAt"/> (fração do tempo) segue o mesmo
/// caminho e a mesma velocidade da original até o fim, em vez de recomeçar a curva do ponto em que estava.
/// </summary>
public sealed class ResumedEasing(Easing original, double resumedAt) : Easing
{
    private readonly double _start = original.Ease(resumedAt);

    public override double Ease(double progress)
    {
        // Com a original já no fim não sobra caminho: a retomada chega direto.
        if (_start >= 1)
            return 1;
        var t = resumedAt + (progress * (1 - resumedAt));
        return (original.Ease(t) - _start) / (1 - _start);
    }
}
