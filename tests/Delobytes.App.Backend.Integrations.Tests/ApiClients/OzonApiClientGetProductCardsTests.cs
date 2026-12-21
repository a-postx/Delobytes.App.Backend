using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

/// <summary>
/// Tests for <see cref="OzonApiClient.GetProductCardsAsync(Guid, ProductCardsCursor?, int, CancellationToken)"/>:
/// one attributes page per request, the paging contract, the card mapping (package dimensions, the
/// description attribute, photos) and the pacing that keeps a multi-page run alive.
/// </summary>
public class OzonApiClientGetProductCardsTests
{
    private const string ApiBaseUrl = "https://api-seller.ozon.ru";
    private const string AttributesUrl = ApiBaseUrl + "/v4/product/info/attributes";

    private readonly Guid _connectionId = Guid.NewGuid();
    private readonly Connection _connection;

    public OzonApiClientGetProductCardsTests()
    {
        _connection = new Connection
        {
            Id = _connectionId,
            ChannelId = Guid.NewGuid(),
            Name = "Ozon",
            ApiKey = "test-key",
            Settings = JsonSerializer.Serialize(new { sellerId = "12345" }),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    [Fact]
    public async Task GetProductCards_FirstPage_SendsVisibilityLimitAndSortWithoutLastId()
    {
        string? requestBody = null;

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", Payload());

        await client.GetProductCardsAsync(_connectionId, cursor: null, limit: 500, CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        body.RootElement.GetProperty("filter").GetProperty("visibility").GetString().Should().Be("VISIBLE");
        body.RootElement.GetProperty("limit").GetInt32().Should().Be(500);
        body.RootElement.GetProperty("sort_dir").GetString().Should().Be("ASC");
        body.RootElement.TryGetProperty("last_id", out _).Should().BeFalse();
    }

    [Fact]
    public async Task GetProductStates_ArchivedScope_SendsArchivedVisibilityAndMapsArchived()
    {
        string? requestBody = null;

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", Payload());

        ApiResponse<ProductStatesData> response = await client.GetProductStatesAsync(
            _connectionId, ProductStateScope.Archived, cursor: null, limit: 500, CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        body.RootElement.GetProperty("filter").GetProperty("visibility").GetString().Should().Be("ARCHIVED");

        response.IsSuccess.Should().BeTrue();
        ChannelProductState state = response.Data!.States.Should().ContainSingle().Subject;
        state.ExternalProductId.Should().Be("1088660899");
        state.Status.Should().Be(ChannelProductStatus.Archived);
        state.ExternalStatus.Should().Be("ARCHIVED");
    }

    [Fact]
    public async Task GetProductStates_AllScope_SendsAllVisibilityAndMapsActive()
    {
        string? requestBody = null;

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", Payload());

        ApiResponse<ProductStatesData> response = await client.GetProductStatesAsync(
            _connectionId, ProductStateScope.All, cursor: null, limit: 100, CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        body.RootElement.GetProperty("filter").GetProperty("visibility").GetString().Should().Be("ALL");

        response.IsSuccess.Should().BeTrue();
        ChannelProductState state = response.Data!.States.Should().ContainSingle().Subject;
        state.Status.Should().Be(ChannelProductStatus.Active);
        state.ExternalStatus.Should().Be("ALL");
    }

    [Fact]
    public async Task GetProductStates_FullPageWithLastId_AdvancesTheCursor()
    {
        string? requestBody = null;

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", Payload(count: 100, lastId: "next-state-token"));

        ApiResponse<ProductStatesData> response = await client.GetProductStatesAsync(
            _connectionId,
            ProductStateScope.Archived,
            new ProductCardsCursor { Token = "current-state-token" },
            100,
            CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        body.RootElement.GetProperty("last_id").GetString().Should().Be("current-state-token");
        response.Data!.NextCursor!.Token.Should().Be("next-state-token");
        response.Data.States.Should().HaveCount(100);
    }

    [Fact]
    public async Task GetProductCards_LimitAboveCeiling_IsClampedToThousand()
    {
        string? requestBody = null;

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", Payload());

        await client.GetProductCardsAsync(_connectionId, cursor: null, limit: 5000, CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        body.RootElement.GetProperty("limit").GetInt32().Should().Be(1000);
    }

    [Fact]
    public async Task GetProductCards_CursorAndLastId_MapBothWays()
    {
        string? requestBody = null;

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", Payload(count: 100, lastId: "next-token"));

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId,
            new ProductCardsCursor { Token = "current-token" },
            100,
            CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        body.RootElement.GetProperty("last_id").GetString().Should().Be("current-token");

        response.Data!.NextCursor!.Token.Should().Be("next-token");

        // An empty last_id is the end of the catalogue, not a cursor.
        (OzonApiClient secondClient, MockHttpMessageHandler secondMock) = BuildClient(_connection);
        secondMock
            .When(HttpMethod.Post, AttributesUrl)
            .Respond("application/json", Payload(count: 100, lastId: string.Empty));

        ApiResponse<ProductCardsData> endOfCatalogue = await secondClient.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        endOfCatalogue.Data!.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task GetProductCards_ShortPageWithPopulatedLastId_ReportsNoNextCursor()
    {
        // Live shape: a catalogue of 95 cards read with limit 100 comes back complete, with total 95
        // and a populated last_id. Asking for the page that cursor implies is what Ozon rejects with
        // 404 "item not found", so the short page must end the walk on its own.
        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .Respond("application/json", Payload(count: 95, total: 95, lastId: "terminal-token"));

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeTrue();
        response.Data!.Cards.Should().HaveCount(95);
        response.Data.NextCursor.Should().BeNull(
            "a page shorter than the limit is the end of the catalogue, whatever last_id says");
    }

    [Fact]
    public async Task GetProductCards_FullPageLosingCardsWithoutSku_StillReportsNextCursor()
    {
        // Three of the hundred rows have no sku and are dropped in mapping. Counting the survivors
        // would read as a short page and silently truncate the import at 97 cards.
        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .Respond("application/json", Payload(count: 100, cardsWithoutSku: 3, lastId: "next-token"));

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.Data!.Cards.Should().HaveCount(97);
        response.Data.NextCursor!.Token.Should().Be("next-token");
    }

    [Fact]
    public async Task GetProductCards_MapsTheMarketplaceArticleNotTheInternalId()
    {
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.ExternalProductId.Should().Be("1088660899");
        card.OfferId.Should().Be("квр-10");
    }

    [Fact]
    public async Task GetProductCards_NameComesFromTopLevelAndDescriptionFromAttribute4191()
    {
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.Name.Should().Be("Top level name");
        card.Description.Should().Be("Right description");
        card.Description.Should().NotBe("Wrong description");
    }

    [Fact]
    public async Task GetProductCards_ConvertsPackageDimensionsAndWeight()
    {
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.LengthCm.Should().Be(57m);
        card.WidthCm.Should().Be(24m);
        card.HeightCm.Should().Be(4m);
        card.WeightKg.Should().Be(0.45m);
    }

    [Fact]
    public async Task GetProductCards_IgnoresProductMeasurementAttributes()
    {
        // Attributes 8415/6433/6469/4082/4497/8962 carry the product's own measurements and would
        // break the assertions above if the mapper read them.
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.LengthCm.Should().Be(57m);
        card.WidthCm.Should().Be(24m);
        card.HeightCm.Should().Be(4m);
    }

    [Fact]
    public async Task GetProductCards_PhotosStartWithPrimaryImageAndPairBothVariants()
    {
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.Photos.Should().HaveCount(14);
        card.Photos[0].Url.Should().Be("https://cdn.example/primary.jpg");
        card.Photos.Count(photo => photo.Url == "https://cdn.example/primary.jpg").Should().Be(2);

        List<string> urls = card.Photos.Select(photo => photo.Url).Distinct().ToList();
        urls.Should().HaveCount(7);

        card.Photos.Select(photo => photo.DisplayOrder).Distinct().Should().Equal(1, 2, 3, 4, 5, 6, 7);

        foreach (string url in urls)
        {
            card.Photos.Where(photo => photo.Url == url).Select(photo => photo.SizeVariant)
                .Should().BeEquivalentTo(new[] { "large", "thumbnail" });
        }
    }

    /// <summary>
    /// The bare URL Ozon reports returns JPEG, which the photo pipeline rejects, so both variants
    /// must be rewritten onto the CDN's WebP size segment before they reach the importer.
    /// </summary>
    [Fact]
    public async Task GetProductCards_PhotoUrlsCarryTheWebPSizeSegmentOfEachVariant()
    {
        string payload = Payload(
            primaryImage: "https://ir.ozone.ru/s3/multimedia-1-z/7696694447.jpg",
            images:
            [
                "https://ir.ozone.ru/s3/multimedia-1-k/7689189908.jpg",
            ]);

        ChannelProductCard card = await GetSingleCardAsync(payload);

        card.Photos.Should().HaveCount(4);

        card.Photos
            .Where(photo => photo.SizeVariant == "thumbnail")
            .Select(photo => photo.Url)
            .Should()
            .Equal(
                "https://ir.ozone.ru/s3/multimedia-1-z/wc328/7696694447.jpg",
                "https://ir.ozone.ru/s3/multimedia-1-k/wc328/7689189908.jpg");

        card.Photos
            .Where(photo => photo.SizeVariant == "large")
            .Select(photo => photo.Url)
            .Should()
            .Equal(
                "https://ir.ozone.ru/s3/multimedia-1-z/wc688/7696694447.jpg",
                "https://ir.ozone.ru/s3/multimedia-1-k/wc688/7689189908.jpg");
    }

    [Fact]
    public async Task GetProductCards_PrimaryImageAlsoInImages_IsEmittedOnce()
    {
        string payload = Payload(images:
        [
            "https://cdn.example/primary.jpg",
            "https://cdn.example/1.jpg",
        ]);

        ChannelProductCard card = await GetSingleCardAsync(payload);

        card.Photos.Count(photo => photo.Url == "https://cdn.example/primary.jpg").Should().Be(2);
        card.Photos.Select(photo => photo.DisplayOrder).Distinct().Should().Equal(1, 2);
    }

    [Fact]
    public async Task GetProductCards_BarcodesFallBackToTheSingleBarcode()
    {
        ChannelProductCard withList = await GetSingleCardAsync(Payload(barcodes: ["111", "222"], barcode: "999"));
        withList.Barcodes.Should().Equal("111", "222");

        ChannelProductCard withSingle = await GetSingleCardAsync(Payload(barcodes: [], barcode: "999"));
        withSingle.Barcodes.Should().Equal("999");
    }

    [Fact]
    public async Task GetProductCards_CardWithoutSku_IsSkipped()
    {
        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .Respond("application/json", Payload(sku: 0));

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeTrue();
        response.Data!.Cards.Should().BeEmpty(
            "a card without a marketplace article cannot be keyed and would collide on \"0\"");
    }

    [Fact]
    public async Task GetProductCards_TooManyRequests_ReturnsFailureAndIssuesNoFurtherRequest()
    {
        int requests = 0;

        Mock<IChannelRateLimiter> rateLimiter = BuildAllowingLimiter();
        rateLimiter
            .Setup(l => l.ReportRateLimitedAsync(It.IsAny<RateLimitScope>(), It.IsAny<RateLimitSignal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTimeOffset.UtcNow.AddSeconds(2));

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection, rateLimiter);

        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(_ =>
            {
                requests++;
                return true;
            })
            .Respond(HttpStatusCode.TooManyRequests, "application/json", "{}");

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeFalse();
        response.ErrorMessage.Should().Contain("Rate limit");
        response.RetryAt.Should().NotBeNull("a throttled page is deferred, so the caller needs the instant to retry");
        requests.Should().Be(1);

        rateLimiter.Verify(
            l => l.ReportRateLimitedAsync(It.IsAny<RateLimitScope>(), It.IsAny<RateLimitSignal>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetProductCards_StampsTheChannelCode()
    {
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.ChannelCode.Should().Be("ozon");
        card.BarcodeType.Should().Be("ozon");
    }

    [Fact]
    public async Task GetProductCards_MapsChannelSpecificData()
    {
        // Ozon used to leave this member empty, so the import compared null with null and reported
        // every card of every run as skipped. The snapshot makes Ozon behave like Wildberries.
        ChannelProductCard card = await GetSingleCardAsync(Payload());

        card.ChannelSpecificData.Should().NotBeNullOrEmpty();

        using JsonDocument channelData = JsonDocument.Parse(card.ChannelSpecificData!);
        JsonElement root = channelData.RootElement;

        root.GetProperty("descriptionAttributeId").GetInt32().Should().Be(4191);
        root.GetProperty("depth").GetDecimal().Should().Be(570m);
        root.GetProperty("width").GetDecimal().Should().Be(240m);
        root.GetProperty("height").GetDecimal().Should().Be(40m);
        root.GetProperty("dimensionUnit").GetString().Should().Be("mm");
        root.GetProperty("weight").GetDecimal().Should().Be(450m);
        root.GetProperty("weightUnit").GetString().Should().Be("g");

        // The attributes are kept whole: unlike the package measurements, they are the card's own
        // content and are not projected onto the neutral fields.
        root.GetProperty("attributes").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task GetProductCards_ChannelSpecificData_CarriesTheNormalisedGallery()
    {
        // Photos are part of the card, so an edit to the gallery has to mark it as updated. The
        // snapshot carries the download variants rather than a copy of the payload.
        ChannelProductCard card = await GetSingleCardAsync(Payload(
            primaryImage: "https://cdn.example/primary.jpg",
            images: ["https://cdn.example/1.jpg"]));

        using JsonDocument channelData = JsonDocument.Parse(card.ChannelSpecificData!);
        JsonElement photos = channelData.RootElement.GetProperty("photos");

        photos.GetArrayLength().Should().Be(4);

        photos[0].GetProperty("order").GetInt32().Should().Be(1);
        photos[0].GetProperty("variant").GetString().Should().Be("large");
        photos[0].GetProperty("url").GetString().Should()
            .Be(OzonPhotoUrl.ToWebP("https://cdn.example/primary.jpg", OzonPhotoUrl.LargeMaxSide));

        photos[1].GetProperty("order").GetInt32().Should().Be(1);
        photos[1].GetProperty("variant").GetString().Should().Be("thumbnail");
        photos[1].GetProperty("url").GetString().Should()
            .Be(OzonPhotoUrl.ToWebP("https://cdn.example/primary.jpg", OzonPhotoUrl.ThumbnailMaxSide));

        photos[2].GetProperty("order").GetInt32().Should().Be(2);
        photos[3].GetProperty("order").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task GetProductCards_SamePayloadTwice_ProducesIdenticalChannelSpecificData()
    {
        ChannelProductCard first = await GetSingleCardAsync(Payload());
        ChannelProductCard second = await GetSingleCardAsync(Payload());

        first.ChannelSpecificData.Should().Be(second.ChannelSpecificData);
    }

    [Fact]
    public async Task GetProductCards_ChangedGallery_ChangesChannelSpecificData()
    {
        ChannelProductCard before = await GetSingleCardAsync(Payload(images: ["https://cdn.example/1.jpg"]));
        ChannelProductCard after = await GetSingleCardAsync(Payload(images: ["https://cdn.example/9.jpg"]));

        before.ChannelSpecificData.Should().NotBe(after.ChannelSpecificData);
    }

    [Fact]
    public async Task GetProductCards_LimiterRefusesBriefly_WaitsAndIssuesOneRequest()
    {
        int requests = 0;
        int acquireCalls = 0;

        Mock<IChannelRateLimiter> rateLimiter = new Mock<IChannelRateLimiter>();
        rateLimiter
            .Setup(l => l.TryAcquireAsync(It.IsAny<RateLimitScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                acquireCalls++;

                return acquireCalls == 1
                    ? new RateLimitAcquireResult { Acquired = false, NextRequestAllowedAt = DateTimeOffset.UtcNow.AddMilliseconds(100) }
                    : new RateLimitAcquireResult { Acquired = true, NextRequestAllowedAt = DateTimeOffset.UtcNow };
            });
        rateLimiter
            .Setup(l => l.ReportSuccessAsync(It.IsAny<RateLimitScope>(), It.IsAny<RateLimitSignal>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection, rateLimiter);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(_ =>
            {
                requests++;
                return true;
            })
            .Respond("application/json", Payload());

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeTrue();
        requests.Should().Be(1);
        acquireCalls.Should().Be(2);
    }

    [Fact]
    public async Task GetProductCards_RefusalPastTolerance_ReturnsFailureWithoutRequesting()
    {
        DateTimeOffset unavailableUntil = DateTimeOffset.UtcNow.AddHours(1);
        int requests = 0;

        Mock<IChannelRateLimiter> rateLimiter = new Mock<IChannelRateLimiter>();
        rateLimiter
            .Setup(l => l.TryAcquireAsync(It.IsAny<RateLimitScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RateLimitAcquireResult { Acquired = false, NextRequestAllowedAt = unavailableUntil });

        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection, rateLimiter);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .With(_ =>
            {
                requests++;
                return true;
            })
            .Respond("application/json", Payload());

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeFalse();
        response.ErrorMessage.Should().Contain(unavailableUntil.ToString("O"));
        response.RetryAt.Should().Be(unavailableUntil, "the caller defers the run until the limiter releases the slot");
        requests.Should().Be(0, "a refusal beyond the tolerance must not spend an HTTP request");
    }

    [Fact]
    public async Task GetProductCards_PermutedAttributes_LeaveChannelSpecificDataIdentical()
    {
        // Both marketplaces permute their attribute array between responses describing an unchanged
        // card, so the snapshot orders it. Without that, Ozon would repeat the Wildberries defect.
        string firstJson = """
        {
            "result": [
                {
                    "id": 1,
                    "sku": 1088660899,
                    "offer_id": "ozon-1",
                    "name": "Permuted attributes",
                    "barcode": "4600000000001",
                    "barcodes": ["4600000000001"],
                    "depth": 570,
                    "width": 240,
                    "height": 40,
                    "dimension_unit": "mm",
                    "weight": 450,
                    "weight_unit": "g",
                    "primary_image": "https://cdn.example/primary.jpg",
                    "images": [],
                    "attributes": [
                        { "id": 85, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Бренд" } ] },
                        { "id": 4191, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Описание" } ] },
                        { "id": 10096, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Цвет" } ] }
                    ]
                }
            ],
            "total": 1,
            "last_id": ""
        }
        """;

        string secondJson = """
        {
            "result": [
                {
                    "id": 1,
                    "sku": 1088660899,
                    "offer_id": "ozon-1",
                    "name": "Permuted attributes",
                    "barcode": "4600000000001",
                    "barcodes": ["4600000000001"],
                    "depth": 570,
                    "width": 240,
                    "height": 40,
                    "dimension_unit": "mm",
                    "weight": 450,
                    "weight_unit": "g",
                    "primary_image": "https://cdn.example/primary.jpg",
                    "images": [],
                    "attributes": [
                        { "id": 10096, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Цвет" } ] },
                        { "id": 85, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Бренд" } ] },
                        { "id": 4191, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Описание" } ] }
                    ]
                }
            ],
            "total": 1,
            "last_id": ""
        }
        """;

        ChannelProductCard first = await GetSingleCardFromJsonAsync(firstJson);
        ChannelProductCard second = await GetSingleCardFromJsonAsync(secondJson);

        first.ChannelSpecificData!.Should().Be(second.ChannelSpecificData);
    }

    [Fact]
    public async Task GetProductCards_AttributesAreOrderedById()
    {
        string json = """
        {
            "result": [
                {
                    "id": 1,
                    "sku": 1088660899,
                    "offer_id": "ozon-1",
                    "name": "Ordered attributes",
                    "barcode": "4600000000001",
                    "barcodes": ["4600000000001"],
                    "depth": 570,
                    "width": 240,
                    "height": 40,
                    "dimension_unit": "mm",
                    "weight": 450,
                    "weight_unit": "g",
                    "primary_image": "https://cdn.example/primary.jpg",
                    "images": [],
                    "attributes": [
                        { "id": 10096, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Цвет" } ] },
                        { "id": 85, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Бренд" } ] },
                        { "id": 4191, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Описание" } ] }
                    ]
                }
            ],
            "total": 1,
            "last_id": ""
        }
        """;

        ChannelProductCard card = await GetSingleCardFromJsonAsync(json);

        using JsonDocument channelData = JsonDocument.Parse(card.ChannelSpecificData!);
        List<long> ids = channelData.RootElement.GetProperty("attributes")
            .EnumerateArray()
            .Select(attribute => attribute.GetProperty("id").GetInt64())
            .ToList();

        ids.Should().Equal(85, 4191, 10096);
    }

    [Fact]
    public async Task GetProductCards_ChangedAttributeValue_ChangesChannelSpecificData()
    {
        string firstJson = """
        {
            "result": [
                {
                    "id": 1,
                    "sku": 1088660899,
                    "offer_id": "ozon-1",
                    "name": "Changed value",
                    "barcode": "4600000000001",
                    "barcodes": ["4600000000001"],
                    "depth": 570,
                    "width": 240,
                    "height": 40,
                    "dimension_unit": "mm",
                    "weight": 450,
                    "weight_unit": "g",
                    "primary_image": "https://cdn.example/primary.jpg",
                    "images": [],
                    "attributes": [
                        { "id": 85, "complex_id": 0, "values": [ { "dictionary_value_id": 0, "value": "Бренд" } ] }
                    ]
                }
            ],
            "total": 1,
            "last_id": ""
        }
        """;

        string secondJson = firstJson.Replace("\"Бренд\"", "\"Другой бренд\"", StringComparison.Ordinal);

        ChannelProductCard first = await GetSingleCardFromJsonAsync(firstJson);
        ChannelProductCard second = await GetSingleCardFromJsonAsync(secondJson);

        first.ChannelSpecificData!.Should().NotBe(second.ChannelSpecificData);
    }

    private async Task<ChannelProductCard> GetSingleCardFromJsonAsync(string json)
    {
        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .Respond("application/json", json);

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeTrue();

        return response.Data!.Cards.Single();
    }

    private async Task<ChannelProductCard> GetSingleCardAsync(string payload)
    {
        (OzonApiClient client, MockHttpMessageHandler mockHttp) = BuildClient(_connection);
        mockHttp
            .When(HttpMethod.Post, AttributesUrl)
            .Respond("application/json", payload);

        ApiResponse<ProductCardsData> response = await client.GetProductCardsAsync(
            _connectionId, cursor: null, limit: 100, CancellationToken.None);

        response.IsSuccess.Should().BeTrue();
        response.Data!.Cards.Should().HaveCountLessOrEqualTo(1);

        return response.Data!.Cards.Single();
    }

    private (OzonApiClient Client, MockHttpMessageHandler MockHttp) BuildClient(
        Connection connection,
        Mock<IChannelRateLimiter>? rateLimiter = null)
    {
        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();

        Mock<IConnectionResolver> resolver = new Mock<IConnectionResolver>();
        resolver
            .Setup(r => r.ResolveByIdAsync(connection.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection);

        OzonAuthHandler authHandler = new OzonAuthHandler(
            resolver.Object, NullLogger<OzonAuthHandler>.Instance)
        {
            InnerHandler = mockHttp,
        };

        OzonApiClient client = new OzonApiClient(
            new HttpClient(authHandler),
            Mock.Of<IHttpClientFactory>(),
            resolver.Object,
            (rateLimiter ?? BuildAllowingLimiter()).Object,
            NullLogger<OzonApiClient>.Instance,
            TimeProvider.System);

        client.SetTemplate(new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = "ozon",
            DisplayName = "Ozon",
            ApiBaseUrl = ApiBaseUrl,
            ApiVersion = "v1",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        return (client, mockHttp);
    }

    private static Mock<IChannelRateLimiter> BuildAllowingLimiter()
    {
        Mock<IChannelRateLimiter> rateLimiter = new Mock<IChannelRateLimiter>();
        rateLimiter
            .Setup(l => l.TryAcquireAsync(It.IsAny<RateLimitScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RateLimitAcquireResult { Acquired = true, NextRequestAllowedAt = DateTimeOffset.UtcNow });
        rateLimiter
            .Setup(l => l.ReportSuccessAsync(It.IsAny<RateLimitScope>(), It.IsAny<RateLimitSignal>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return rateLimiter;
    }

    /// <summary>
    /// Builds one attributes response. <paramref name="count"/> drives the page length, because the
    /// client reads the terminal page from it: Ozon sends a populated last_id even when the page is
    /// the last one, so a single-item payload cannot describe "there is more".
    /// </summary>
    private static string Payload(
        long sku = 1088660899,
        string? lastId = null,
        List<string>? barcodes = null,
        string barcode = "4600000000001",
        List<string>? images = null,
        int count = 1,
        int? total = null,
        int cardsWithoutSku = 0,
        string primaryImage = "https://cdn.example/primary.jpg")
    {
        List<string> imageList = images ??
        [
            "https://cdn.example/1.jpg",
            "https://cdn.example/2.jpg",
            "https://cdn.example/3.jpg",
            "https://cdn.example/4.jpg",
            "https://cdn.example/5.jpg",
            "https://cdn.example/6.jpg",
        ];

        List<object> result = new List<object>(count);

        for (int index = 0; index < count; index++)
        {
            result.Add(new
            {
                id = 577954855L + index,
                sku = index < cardsWithoutSku ? 0L : sku + index,
                offer_id = "квр-10",
                name = "Top level name",
                barcode,
                barcodes = barcodes ?? ["4600000000001", "4600000000002"],
                depth = 570,
                width = 240,
                height = 40,
                dimension_unit = "mm",
                weight = 450,
                weight_unit = "g",
                primary_image = primaryImage,
                images = imageList,
                attributes = new object[]
                {
                    new
                    {
                        id = 4180,
                        complex_id = 0,
                        values = new[] { new { dictionary_value_id = 0, value = "Wrong description" } },
                    },
                    new
                    {
                        id = 4191,
                        complex_id = 0,
                        values = new[] { new { dictionary_value_id = 0, value = "Right description" } },
                    },
                    new { id = 8415, complex_id = 0, values = new[] { new { dictionary_value_id = 0, value = "55" } } },
                    new { id = 6433, complex_id = 0, values = new[] { new { dictionary_value_id = 0, value = "111" } } },
                    new { id = 6469, complex_id = 0, values = new[] { new { dictionary_value_id = 0, value = "222" } } },
                    new { id = 4082, complex_id = 0, values = new[] { new { dictionary_value_id = 0, value = "58×30×4" } } },
                    new { id = 4497, complex_id = 0, values = new[] { new { dictionary_value_id = 0, value = "333" } } },
                    new { id = 8962, complex_id = 0, values = new[] { new { dictionary_value_id = 0, value = "444" } } },
                },
            });
        }

        object payload = new
        {
            result,
            total = total ?? count,
            last_id = lastId ?? string.Empty,
        };

        return JsonSerializer.Serialize(payload);
    }
}
