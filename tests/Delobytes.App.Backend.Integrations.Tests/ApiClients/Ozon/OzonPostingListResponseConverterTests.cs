using System.Text.Json;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon.Dtos;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients.Ozon;

/// <summary>
/// Tests that both posting-list body shapes read through <see cref="OzonJson.Options"/>: the flat
/// <c>v3/posting/fbo/list</c> page and the <c>result</c>-wrapped <c>v4/posting/fbs/list</c> page.
/// </summary>
public class OzonPostingListResponseConverterTests
{
    private const string FlatBody = """
    {
        "has_next": true,
        "cursor": "cursor-1",
        "postings": [ { "posting_number": "p-1", "order_id": 1 } ]
    }
    """;

    private const string WrappedBody = """
    {
        "result": {
            "has_next": false,
            "cursor": "",
            "postings": [ { "posting_number": "p-2", "order_id": 2 } ]
        }
    }
    """;

    private const string WrappedEmptyBody = """
    { "result": { "has_next": false, "cursor": "", "postings": [] } }
    """;

    [Fact]
    public void Read_FlatBody_ReadsThePage()
    {
        OzonPostingListResponse? page =
            JsonSerializer.Deserialize<OzonPostingListResponse>(FlatBody, OzonJson.Options);

        page.Should().NotBeNull();
        page!.HasNext.Should().BeTrue();
        page.Cursor.Should().Be("cursor-1");
        page.Postings.Should().ContainSingle().Which.PostingNumber.Should().Be("p-1");
    }

    [Fact]
    public void Read_WrappedBody_UnwrapsTheResultMember()
    {
        OzonPostingListResponse? page =
            JsonSerializer.Deserialize<OzonPostingListResponse>(WrappedBody, OzonJson.Options);

        page.Should().NotBeNull();
        page!.HasNext.Should().BeFalse();
        page.Postings.Should().ContainSingle().Which.OrderId.Should().Be(2);
    }

    [Fact]
    public void Read_WrappedEmptyPage_ReadsAnEmptyPageRatherThanAMissingOne()
    {
        OzonPostingListResponse? page =
            JsonSerializer.Deserialize<OzonPostingListResponse>(WrappedEmptyBody, OzonJson.Options);

        page.Should().NotBeNull();
        page!.Postings.Should().NotBeNull().And.BeEmpty();
    }
}
