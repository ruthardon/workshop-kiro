using PayShield.Api.Infrastructure;
using PayShield.Api.Services;

namespace PayShield.Api.Tests;

public class ValidationTests
{
    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(1, 100, 0)]
    [InlineData(0, 20, 1)]
    [InlineData(-3, 20, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 101, 1)]
    [InlineData(0, 0, 2)]
    public void ValidatePaging_CuentaLosCamposInvalidos(int page, int pageSize, int invalidFields)
    {
        var errors = new ValidationErrors();
        QueryValidation.ValidatePaging(page, pageSize, errors);

        if (invalidFields == 0)
        {
            errors.ThrowIfAny();
            return;
        }
        var ex = Assert.Throws<RequestValidationException>(errors.ThrowIfAny);
        Assert.Equal(invalidFields, ex.Errors.Count);
    }

    [Theory]
    [InlineData(1, 20, 0)]
    [InlineData(3, 20, 40)]
    public void Offset_CalculaElDesplazamiento(int page, int size, int expected) =>
        Assert.Equal(expected, QueryValidation.Offset(page, size));

    [Theory]
    [InlineData("453201******8899", true)]
    [InlineData("453201****8899", true)]
    [InlineData("453201*********8899", true)]
    [InlineData("453201***8899", false)]
    [InlineData("4532010000008899", false)]
    [InlineData("45320******18899", false)]
    [InlineData("", false)]
    public void IsMaskedPan_SoloAceptaFormatoEnmascarado(string value, bool expected) =>
        Assert.Equal(expected, QueryValidation.IsMaskedPan(value));

    [Fact]
    public void IsPanHash_Acepta64HexEnMinuscula()
    {
        Assert.True(QueryValidation.IsPanHash(new string('a', 64)));
        Assert.False(QueryValidation.IsPanHash(new string('A', 64)));
        Assert.False(QueryValidation.IsPanHash(new string('a', 63)));
        Assert.False(QueryValidation.IsPanHash(new string('g', 64)));
    }

    [Fact]
    public void ValidationErrors_AgrupaMensajesPorCampo()
    {
        var errors = new ValidationErrors();
        errors.Add("page", "a");
        errors.Add("page", "b");
        errors.Add("status", "c");

        var ex = Assert.Throws<RequestValidationException>(errors.ThrowIfAny);
        Assert.Equal(["a", "b"], ex.Errors["page"]);
        Assert.Equal(["c"], ex.Errors["status"]);
    }

    [Fact]
    public void ValidationErrors_SinErrores_NoLanza() => new ValidationErrors().ThrowIfAny();
}
