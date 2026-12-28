using System.Net;
using System.Text;
using UglyToad.PdfPig;

namespace Legacy.Maliev.DocumentService.Tests;

public sealed class DocumentOrderLabelWireTests
{
    [Fact]
    public async Task LegacyWireValues_RenderThroughTheOrderLabelEndpoint()
    {
        await using var factory = new DocumentHttpAcceptanceTests.DocumentFactory();
        using var client = factory.Client();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var content = new StringContent("""
            {"Id":710543,"Name":"LEGACY-LABEL","Name":null,"OrderQuantity":"17","OrderQuantity":null,
             "ManufactureQuantity":5,"RemainingQuantity":12,"Process":"MILL","Material":"ABS",
             "Color":"BLUE","SurfaceFinish":"MATT","Description":"SAMPLE"}
            """, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/Pdfs/orderlabel", content, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync(deadline.Token));
        Assert.Equal(1, pdf.NumberOfPages);
        var text = pdf.GetPage(1).Text;
        Assert.Contains("710543", text, StringComparison.Ordinal);
        Assert.Contains("LEGACY-LABEL", text, StringComparison.Ordinal);
        Assert.Contains("ORDERED: 17, SHIPPED: 5, REMAINING: 12", text, StringComparison.Ordinal);
    }
}
