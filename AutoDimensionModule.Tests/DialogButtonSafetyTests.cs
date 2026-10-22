using RevitUtils.Failures;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DialogButtonSafetyTests
{
    [Theory]
    [InlineData("Нет")]
    [InlineData("Не сохранять проект")]
    [InlineData("Освободить все элементы и рабочие наборы")]
    [InlineData("Освободить элементы и рабочие наборы")]
    [InlineData("Освободить неизмененные элементы и рабочие наборы")]
    [InlineData("Удалить размер(ы)")]
    public void DestructiveButtonsAreNotAutoClickedByText(string text)
        => Assert.DoesNotContain(text, DialogButtonSelector.KnownButtonTexts);

    [Fact]
    public void ChoosesOkOverDestructiveButton()
    {
        DialogButtonInfo[] buttons =
        [
            new(new IntPtr(1), 1001, "Не сохранять проект", IsEnabled: true, IsVisible: true),
            new(new IntPtr(2), 1, "OK", IsEnabled: true, IsVisible: true),
        ];

        DialogButtonInfo? selected = DialogButtonSelector.SelectButton(buttons, preferredControlId: null, defaultControlId: null);

        Assert.Equal("OK", selected?.Text);
    }
}
