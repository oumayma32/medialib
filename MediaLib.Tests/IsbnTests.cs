using MediaLib.Shared;

namespace MediaLib.Tests;

public class IsbnTests
{
    [Theory]
    [InlineData("9780306406157")]
    [InlineData("978-0-306-40615-7")]
    [InlineData("0306406152")]
    [InlineData("080442957X")]
    public void Isbn_valides(string isbn) => Assert.True(IsbnHelper.EstValide(isbn));

    [Theory]
    [InlineData("9780306406158")]
    [InlineData("0306406153")]
    [InlineData("12345")]
    [InlineData("")]
    [InlineData("abcdefghij")]
    public void Isbn_invalides(string isbn) => Assert.False(IsbnHelper.EstValide(isbn));

    [Fact]
    public void Cle_calculee_est_toujours_valide()
    {
        for (var i = 0; i < 200; i++)
            Assert.True(IsbnHelper.EstValide(IsbnHelper.CompleterIsbn13($"978{200_000_000 + i * 7919:D9}")));
    }
}
