using System.Windows.Controls;

namespace v2rayN.Base;

/// <summary>Common marker for the profile grid columns that carry an ExName.</summary>
internal interface IMyDGColumn
{
    string ExName { get; }
}

internal class MyDGTextColumn : DataGridTextColumn, IMyDGColumn
{
    public string ExName { get; set; }
}

/// <summary>
/// Template column variant (e.g. the delay column with flag image + text)
/// that keeps the same ExName-based header/sort/storage behaviour as
/// <see cref="MyDGTextColumn"/>.
/// </summary>
internal class MyDGTemplateColumn : DataGridTemplateColumn, IMyDGColumn
{
    public string ExName { get; set; }
}
