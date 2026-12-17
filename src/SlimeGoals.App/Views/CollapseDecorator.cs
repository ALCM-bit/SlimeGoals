using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.VisualTree;
using SlimeGoals.App.ViewModels;

namespace SlimeGoals.App.Views;

/// <summary>
/// Caixa de um cartão do Hoje que fecha a altura dele quando a meta sai da vista (spec Concluídas no Hoje §4, "A
/// animação"). Mede o filho inteiro, com a margem de baixo dele, e ocupa a altura × <see cref="Openness"/>; o filho fica
/// no alto, com a altura toda, e o que passa da caixa é recortado. Com <see cref="Openness"/> 1 o layout é o mesmo de sem
/// a caixa. A largura não muda.
/// <para>
/// <see cref="Openness"/>, <see cref="Visual.Opacity"/> e <see cref="Visual.RenderTransform"/> mudam com as transições
/// do fechamento (<see cref="TodayListMotion.Collapse"/>): os estilos do Hoje fecham, esmaecem, sobem e diminuem a caixa
/// inteira, com o recorte junto. Na caixa, e não no cartão, a opacidade se soma à do cartão cumprido (0,7) em vez de
/// disputar com ela.
/// </para>
/// </summary>
public sealed class CollapseDecorator : Decorator
{
    public static readonly StyledProperty<double> OpennessProperty =
        AvaloniaProperty.Register<CollapseDecorator, double>(nameof(Openness), 1);

    public static readonly StyledProperty<bool> AnimateInProperty =
        AvaloniaProperty.Register<CollapseDecorator, bool>(nameof(AnimateIn));

    public static readonly StyledProperty<TimeSpan> CollapseElapsedProperty =
        AvaloniaProperty.Register<CollapseDecorator, TimeSpan>(nameof(CollapseElapsed));

    private readonly Transitions _transitions =
    [
        new DoubleTransition { Property = OpennessProperty, Duration = TodayListMotion.Collapse, Easing = new CubicEaseInOut() },
        new DoubleTransition { Property = OpacityProperty, Duration = TodayListMotion.Collapse, Easing = new CubicEaseInOut() },
        new TransformOperationsTransition
        {
            Property = RenderTransformProperty, Duration = TodayListMotion.Collapse, Easing = new CubicEaseInOut(),
        },
    ];

    private bool _entered;
    private bool _resumed;

    static CollapseDecorator()
    {
        AffectsMeasure<CollapseDecorator>(OpennessProperty);
        ClipToBoundsProperty.OverrideDefaultValue<CollapseDecorator>(true);
    }

    public CollapseDecorator() => Transitions = _transitions;

    /// <summary>Quanto da altura do filho a caixa ocupa: 1, toda; 0, nada. Fora de 0..1 vale o limite.</summary>
    public double Openness
    {
        get => GetValue(OpennessProperty);
        set => SetValue(OpennessProperty, value);
    }

    /// <summary>
    /// A caixa entra fechada e esmaecida e abre (o cartão que chega à vista aberta). Vale ao entrar na tela e a cada vez
    /// que liga: o Hoje reaproveita o cartão, então a caixa que saiu da vista e volta já está carregada. Quem liga é a
    /// página, só no cartão que acabou de aparecer.
    /// </summary>
    public bool AnimateIn
    {
        get => GetValue(AnimateInProperty);
        set => SetValue(AnimateInProperty, value);
    }

    /// <summary>
    /// Quanto do fechamento já tinha passado quando a caixa nasceu fechando (o cartão recriado por uma recarga no meio
    /// dele). Ela entra no ponto da curva em que a anterior estava e fecha no tempo que falta, para chegar ao fim junto com
    /// a partida, sem os cartões de baixo saltarem. Vale só até a caixa carregar.
    /// </summary>
    public TimeSpan CollapseElapsed
    {
        get => GetValue(CollapseElapsedProperty);
        set => SetValue(CollapseElapsedProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        return size.WithHeight(size.Height * Math.Clamp(Openness, 0, 1));
    }

    /// <summary>O filho fica no alto com a altura que pediu: o que passa da caixa é recortado embaixo.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            var area = new Rect(finalSize).Deflate(Padding);
            child.Arrange(area.WithHeight(Math.Max(area.Height, child.DesiredSize.Height)));
        }
        return finalSize;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Antes do primeiro quadro: no Loaded o cartão já teria sido desenhado aberto.
        if (AnimateIn)
            Enter();
        Resume();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Sumir ou voltar à vista não anima: o cartão que terminou de sair reaparece (na outra vista) no valor final,
        // sem a transição de volta que ainda andava.
        if (change.Property == IsVisibleProperty)
            Settle(() => { });
        // O binding que chega depois de a caixa entrar na árvore, ou a volta de uma caixa já carregada à vista.
        else if (change.Property == AnimateInProperty)
        {
            if (!AnimateIn)
                _entered = false;
            else if (this.IsAttachedToVisualTree())
                Enter();
        }
        else if (change.Property == CollapseElapsedProperty && this.IsAttachedToVisualTree() && !IsLoaded)
            Resume();
    }

    /// <summary>
    /// Continua um fechamento começado por outra caixa: sem transição, vai ao ponto da curva de quanto já passou; depois,
    /// as transições do resto da curva levam aos valores dos estilos no tempo que falta. Uma vez só por caixa.
    /// </summary>
    private void Resume()
    {
        var elapsed = CollapseElapsed;
        if (_resumed || elapsed <= TimeSpan.Zero || elapsed >= TodayListMotion.Collapse)
            return;
        _resumed = true;
        var easing = new CubicEaseInOut();
        var done = easing.Ease(elapsed / TodayListMotion.Collapse);
        // Sem transições, os valores são os alvos dos estilos, mesmo que um fechamento inteiro já tivesse começado.
        Transitions = null;
        var openness = GetValue(OpennessProperty);
        var opacity = GetValue(OpacityProperty);
        var transform = TransformOperations.Interpolate(TransformOperations.Identity,
            RenderTransform as TransformOperations ?? TransformOperations.Identity, done);
        // De aberta (1, 1, sem transformação) até o alvo, na fração já fechada.
        SetValue(OpennessProperty, 1 + (openness - 1) * done);
        SetValue(OpacityProperty, 1 + (opacity - 1) * done);
        SetValue(RenderTransformProperty, transform);
        Transitions = Remaining(TodayListMotion.Collapse - elapsed, new TailEasing(easing, done, elapsed / TodayListMotion.Collapse));
        ClearValue(OpennessProperty);
        ClearValue(OpacityProperty);
        ClearValue(RenderTransformProperty);
    }

    private static Transitions Remaining(TimeSpan duration, Easing easing) =>
    [
        new DoubleTransition { Property = OpennessProperty, Duration = duration, Easing = easing },
        new DoubleTransition { Property = OpacityProperty, Duration = duration, Easing = easing },
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = duration, Easing = easing },
    ];

    /// <summary>
    /// O resto de uma curva a partir de <paramref name="start"/> (fração do tempo), reescalado para 0..1: a caixa
    /// recriada segue a mesma curva da anterior, sem degrau.
    /// </summary>
    private sealed class TailEasing(Easing whole, double done, double start) : Easing
    {
        public override double Ease(double progress) =>
            done >= 1 ? 1 : (whole.Ease(start + progress * (1 - start)) - done) / (1 - done);
    }

    /// <summary>
    /// Fechada e esmaecida sem transição; ao soltar os valores, as transições levam a caixa ao que os estilos pedem. Uma
    /// vez por entrada: só volta a valer depois de <see cref="AnimateIn"/> desligar.
    /// </summary>
    private void Enter()
    {
        if (_entered)
            return;
        _entered = true;
        Settle(() =>
        {
            SetValue(OpennessProperty, 0d);
            SetValue(OpacityProperty, 0d);
        });
        ClearValue(OpennessProperty);
        ClearValue(OpacityProperty);
    }

    /// <summary>Encerra as transições em curso (os valores vão direto ao alvo), aplica a mudança e as liga de novo.</summary>
    private void Settle(Action change)
    {
        Transitions = null;
        change();
        Transitions = _transitions;
    }
}
