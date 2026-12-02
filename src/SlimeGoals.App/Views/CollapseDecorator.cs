using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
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
    /// A caixa entra fechada e esmaecida e abre ao entrar na tela (o cartão que chega à vista aberta). Vale só até ela
    /// carregar: ligar depois, com a caixa já à vista, não a fecha de novo.
    /// </summary>
    public bool AnimateIn
    {
        get => GetValue(AnimateInProperty);
        set => SetValue(AnimateInProperty, value);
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
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Sumir ou voltar à vista não anima: o cartão que terminou de sair reaparece (na outra vista) no valor final,
        // sem a transição de volta que ainda andava.
        if (change.Property == IsVisibleProperty)
            Settle(() => { });
        // O binding que chega depois de a caixa entrar na árvore, ainda antes de ela carregar.
        else if (change.Property == AnimateInProperty && AnimateIn && this.IsAttachedToVisualTree() && !IsLoaded)
            Enter();
    }

    /// <summary>
    /// Fechada e esmaecida sem transição; ao soltar os valores, as transições levam a caixa ao que os estilos pedem. Uma
    /// vez só por caixa.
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
