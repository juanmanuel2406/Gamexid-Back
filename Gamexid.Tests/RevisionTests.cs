using System.Text;
using Gamexid.Api.PcBuilder;
using Gamexid.Services;
using Xunit;

namespace Gamexid.Tests;

public class RevisionTests
{
    [Theory]
    [InlineData("VGA MSI RTX 3060 VENTUS 2X OC 12GB NVIDIA", "gpu")]
    [InlineData("VGA AMD RADEON RX 7600", "gpu")]
    [InlineData("PLACA DE VIDEO NVIDIA GTX 1650", "gpu")]
    [InlineData("CABLE VGA 1.8 Mts", null)]
    [InlineData("ADAPTADOR DVI A VGA", null)]
    public void PortalGraphicsCardsExcludeVgaAccessories(string name, string? category)
        => Assert.Equal(category, PcCompatibility.Category(name));

    private static GamingCityProduct P(string name) => new("1", name, "", "", "", 100, 10);
    [Theory]
    [InlineData("PROCESADOR AMD RYZEN 5 3400G", "MOTHER B550M AM4", "incompatible")]
    [InlineData("PROCESADOR AMD RYZEN 5 5600", "MOTHER B650M", "incompatible")]
    [InlineData("PROCESADOR AMD RYZEN 5 7600", "MOTHER B550M", "incompatible")]
    [InlineData("PROCESADOR INTEL CORE I5-12400F", "MOTHER B560M", "incompatible")]
    [InlineData("PROCESADOR INTEL CORE I5-12400F", "MOTHER B760M DDR4", "checked")]
    [InlineData("PROCESADOR INTEL CORE I5-9400F", "MOTHER B250M LGA1151", "incompatible")]
    [InlineData("PROCESADOR AMD RYZEN 5 5600G", "MOTHER B550M AM4", "checked")]
    public void SocketAndGenerationAreCheckedWithoutExplicitLabels(string cpu, string board, string status)
    {
        var checks = PcHardware.Board(P(cpu), P(board));
        Assert.Contains(checks, c => c.Status == status);
        if (status == "checked") Assert.DoesNotContain(checks, c => c.Status == "incompatible");
    }
    [Theory]
    [InlineData("PROCESADOR AMD RYZEN 5 5600", "required")]
    [InlineData("PROCESADOR AMD RYZEN 5 5600G", "integrated")]
    [InlineData("PROCESADOR AMD RYZEN 5 7500F", "required")]
    [InlineData("PROCESADOR AMD RYZEN 5 7600", "integrated")]
    [InlineData("PROCESADOR INTEL CORE I5-12400F", "required")]
    [InlineData("PROCESADOR INTEL CORE I5-12400", "integrated")]
    [InlineData("PROCESADOR INTEL CORE ULTRA 7 265KF", "required")]
    [InlineData("PROCESADOR SIN MODELO", "unknown")]
    public void GraphicsUseExactCpuVariant(string name, string expected) => Assert.Equal(expected, PcHardware.Graphics(P(name)).Status);

    [Fact]
    public void SaasPdfKeepsColumnsWrappedNameAndReference()
    {
        var result = new PdfInvoiceExtractor().Extract(Pdf());
        Assert.Equal("A00010-00020177", result.Reference);
        Assert.Equal(2, result.Lines.Length);
        var first = result.Lines[0];
        Assert.Equal("47113877971431", first.Ean);
        Assert.Null(first.Expected);
        Assert.Equal(188000m, first.UnitPrice);
        Assert.Equal(188000m, first.Total);
        Assert.Null(first.Currency);
        var second = result.Lines[1];
        Assert.Equal(1m, second.Expected);
        Assert.Equal("GABINETE SENTEY ARGB BLACK", second.Name);
        Assert.Equal(47740m, second.UnitPrice);
        Assert.Equal(47740m, second.Total);
    }
    internal static byte[] Pdf()
    {
        var content = new StringBuilder();
        void Text(int x, int y, string value) => content.Append($"BT /F1 8 Tf {x} {y} Td ({value}) Tj ET\n");
        Text(330,730,"PEDIDO PARA SUCURSAL"); Text(330,715,"N A00010-00020177");
        foreach (var (x,t) in new[] {(44,"Codigo"),(121,"Cant."),(146,"Producto"),(383,"Precio"),(436,"IVA"),(467,"Bonif."),(521,"Importe")}) Text(x,568,t);
        Text(44,550,"47113877971431"); Text(146,550,"MOTHER AM5"); Text(362,550,"$ 188.000,00"); Text(425,550,"10.5 %"); Text(466,550,"0.00 %"); Text(505,550,"$ 188.000,00");
        Text(44,520,"812366021915"); Text(121,520,"1"); Text(146,520,"GABINETE SENTEY"); Text(146,510,"ARGB BLACK"); Text(367,520,"$ 47.740,00"); Text(425,520,"10.5 %"); Text(466,520,"0.00 %"); Text(510,520,"$ 47.740,00");
        var stream=content.ToString();
        var objects=new[] {"<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>", $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}endstream"};
        var pdf=new StringBuilder("%PDF-1.4\n"); var offsets=new List<int>();
        for(var i=0;i<objects.Length;i++) { offsets.Add(pdf.Length); pdf.Append($"{i+1} 0 obj\n{objects[i]}\nendobj\n"); }
        var xref=pdf.Length; pdf.Append($"xref\n0 {objects.Length+1}\n0000000000 65535 f \n");
        foreach(var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length+1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
