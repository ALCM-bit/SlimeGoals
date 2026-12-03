using CommunityToolkit.Mvvm.ComponentModel;

namespace SlimeGoals.App.ViewModels;

/// <summary>Base de toda página navegável pelo shell (barra lateral no desktop, navegação inferior no Android).</summary>
public abstract class PageViewModel : ObservableObject
{
    public abstract string Title { get; }

    /// <summary>Nome na barra de baixo do celular, onde o título inteiro não cabe.</summary>
    public virtual string ShortTitle => Title;

    /// <summary>Chave do ícone da navegação inferior (recurso <c>Icon{IconKey}</c> do tema); vazio = sem ícone.</summary>
    public virtual string IconKey => "";

    /// <summary>Chamado pelo shell quando a página passa a ser exibida (ex.: recarregar dados).</summary>
    public virtual void Activate() { }

    /// <summary>Chamado pelo shell quando a página deixa de ser exibida (ex.: esquecer o que foi digitado de sensível).</summary>
    public virtual void Deactivate() { }

    /// <summary>A pessoa voltou ao app com esta página aberta (o app saiu do segundo plano ou a janela voltou ao foco).</summary>
    public virtual void Resume() { }

    /// <summary>
    /// O app voltou de verdade: Android, retomada que dura; desktop, janela que passou de escondida a visível. Trocar o
    /// foco entre janelas não conta (isso é o <see cref="Resume"/> do desktop).
    /// </summary>
    public virtual void AppReturned() { }

    /// <summary>Voltar do sistema: fecha o que a página tem aberto por dentro. Falso se não havia nada a fechar.</summary>
    public virtual bool TryGoBack() => false;
}
