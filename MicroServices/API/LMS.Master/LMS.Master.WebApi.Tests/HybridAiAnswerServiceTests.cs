using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.BusinessSerive.AI.Services;
using LMS.Master.DTO;
using LMS.Master.DTO.AI;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class HybridAiAnswerServiceTests
    {
        [Fact]
        public async Task AnswerAsync_DocumentOnlyQuestion_UsesExistingRagFlowOnly()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            var ragResponse = new RagAnswerResult(
                "Cancellation policy answer",
                new[] { new RagSource("doc-1", "policy.pdf", 2, 0.9123) });

            ragService
                .Setup(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(ragResponse);

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("What is our cancellation policy?"),
                CancellationToken.None);

            Assert.Equal("Cancellation policy answer", result.Answer);
            Assert.Single(result.Sources);

            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Once);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Never);
            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task AnswerAsync_LivePricingQuestion_UsesPricingAndChatWithoutRagRetrieval()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            pricingService
                .Setup(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedLaundryPricingResult(
                    true,
                    string.Empty,
                    "tenant@example.com",
                    "S1",
                    new[]
                    {
                        new LaundryItemPriceDto
                        {
                            ServiceType = "Wash",
                            Category = "Shirts",
                            ItemName = "Formal Shirt",
                            UnitPrice = 49
                        }
                    }));

            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("Current shirt washing price is 49.");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("How much does shirt washing cost?"),
                CancellationToken.None);

            Assert.Contains("49", result.Answer);
            Assert.Empty(result.Sources);

            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Once);
            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task AnswerAsync_CombinedQuestion_UsesBothRagEvidenceAndLivePricing()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            ragService
                .Setup(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), false))
                .ReturnsAsync(new RagAnswerWithEvidenceResult(
                    "Should not be used as evidence",
                    new[] { new RagSource("doc-1", "policy.pdf", 4, 0.8777) },
                    new[]
                    {
                        new RagEvidenceChunk("doc-1", "policy.pdf", 4, "Cancellation policy requires 24-hour notice.", 0.8777)
                    }));

            pricingService
                .Setup(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedLaundryPricingResult(
                    true,
                    string.Empty,
                    "tenant@example.com",
                    "S1",
                    new[]
                    {
                        new LaundryItemPriceDto
                        {
                            ServiceType = "Wash",
                            Category = "Shirts",
                            ItemName = "Formal Shirt",
                            UnitPrice = 49
                        }
                    }));

            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("Shirt washing is 49 and cancellation requires 24-hour notice.");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Show shirt washing price and explain our laundry policy."),
                CancellationToken.None);

            Assert.Contains("49", result.Answer);
            Assert.Single(result.Sources);
            Assert.Equal("policy.pdf", result.Sources[0].FileName);

            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), false), Times.Once);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Once);
            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task AnswerAsync_CombinedQuestion_UsesRawRetrievedChunksInHybridPrompt()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            ragService
                .Setup(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), false))
                .ReturnsAsync(new RagAnswerWithEvidenceResult(
                    "Generated summary that should not be used as evidence context.",
                    new[] { new RagSource("doc-1", "policy.pdf", 7, 0.8111) },
                    new[]
                    {
                        new RagEvidenceChunk("doc-1", "policy.pdf", 7, "Original policy chunk text A.", 0.8111),
                        new RagEvidenceChunk("doc-1", "policy.pdf", 8, "Original policy chunk text B.", 0.7999)
                    }));

            pricingService
                .Setup(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedLaundryPricingResult(
                    true,
                    string.Empty,
                    "tenant@example.com",
                    "S1",
                    new[]
                    {
                        new LaundryItemPriceDto
                        {
                            ServiceType = "Iron",
                            Category = "Trousers",
                            ItemName = "Formal Trouser",
                            UnitPrice = 30
                        }
                    }));

            IReadOnlyList<ChatMessage> capturedMessages = null;
            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .Callback<IReadOnlyList<ChatMessage>, CancellationToken>((messages, _) => capturedMessages = messages)
                .ReturnsAsync("Final answer");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Show trouser ironing price and explain cancellation policy."),
                CancellationToken.None);

            Assert.Equal("Final answer", result.Answer);
            Assert.NotNull(capturedMessages);
            var userPrompt = capturedMessages.Last(x => x.Role == "user").Content;
            Assert.Contains("Original policy chunk text A.", userPrompt);
            Assert.Contains("Original policy chunk text B.", userPrompt);
            Assert.Contains("<document-content>", userPrompt);
            Assert.DoesNotContain("Generated summary that should not be used as evidence context.", userPrompt);
        }

        [Fact]
        public async Task AnswerAsync_PricingFailure_ReturnsSafeNoPriceMessageWithoutFabrication()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            pricingService
                .Setup(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedLaundryPricingResult(
                    false,
                    "Tenant/store scope headers are required for pricing access.",
                    string.Empty,
                    string.Empty,
                    Array.Empty<LaundryItemPriceDto>()));

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Show current laundry prices."),
                CancellationToken.None);

            Assert.Contains("Live pricing is currently unavailable", result.Answer);
            Assert.DoesNotContain("ServiceType", result.Answer);
            Assert.Empty(result.Sources);

            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
        }

        [Fact]
        public void DetermineIntentForTests_ClassifiesExpectedSampleQuestions()
        {
            Assert.Equal("LivePricing", HybridAiAnswerService.DetermineIntentForTests("How much does shirt washing cost?"));
            Assert.Equal("LivePricing", HybridAiAnswerService.DetermineIntentForTests("What is the rate for ironing trousers?"));
            Assert.Equal("LivePricing", HybridAiAnswerService.DetermineIntentForTests("Show current laundry prices."));
            Assert.Equal("DocumentOnly", HybridAiAnswerService.DetermineIntentForTests("What is our cancellation policy?"));
            Assert.Equal("DocumentAndPricing", HybridAiAnswerService.DetermineIntentForTests("Show shirt washing price and explain our laundry policy."));
            Assert.Equal("DocumentOnly", HybridAiAnswerService.DetermineIntentForTests("What is the amount of users created yesterday?"));
            Assert.Equal("DocumentAndPricing", HybridAiAnswerService.DetermineIntentForTests("Compare the men's shirt prices from the uploaded laundry price list with the current live prices in Service & Item Master."));
            Assert.Equal("DocumentAndPricing", HybridAiAnswerService.DetermineIntentForTests("Compare uploaded prices with current prices."));
            Assert.Equal("DocumentAndPricing", HybridAiAnswerService.DetermineIntentForTests("Compare document prices with live prices."));
            Assert.Equal("LivePricing", HybridAiAnswerService.DetermineIntentForTests("What is the current washing price of a shirt?"));
            Assert.Equal("LivePricing", HybridAiAnswerService.DetermineIntentForTests("What are the current laundry prices?"));
            Assert.Equal("DocumentOnly", HybridAiAnswerService.DetermineIntentForTests("What is the price of a shirt according to the uploaded document?"));
            Assert.Equal("DocumentOnly", HybridAiAnswerService.DetermineIntentForTests("What prices are mentioned in the uploaded document?"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("Show total orders and pending orders for this month"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("Give me dashboard KPI summary for last 7 days"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("How many orders do we have?"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("How many orders were created today?"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("What is the number of orders?"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("Show order count."));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("Count orders this month."));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("How many pending orders do we have?"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("How many orders are processing?"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("Give me today's order summary."));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("Who has outstanding balances?"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("Which customer has the highest outstanding amount?"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("Show the top 10 customers with pending payments."));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("Show customer-wise outstanding amounts."));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("highest pending amount"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("highest outstanding balance"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("top customer by pending amount"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("customers with outstanding dues"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("highest outstanding balanc"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("highest pending amont"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("top custmer by pending amount"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("pending amounts"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("pending amount"));
            Assert.Equal("BusinessAnalytics", HybridAiAnswerService.DetermineIntentForTests("outstanding amounts"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("customer pending amounts"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("top customers by pending amounts"));
            Assert.Equal("DocumentOnly", HybridAiAnswerService.DetermineIntentForTests("pending amounts in uploaded document"));
            Assert.Equal("CustomerInsights", HybridAiAnswerService.DetermineIntentForTests("customer outstanding balnce"));
        }

        [Fact]
        public async Task AnswerAsync_AnalyticsQuestion_UsesAnalyticsOnly_NoRagOrPricing()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            storeConfigurationProvider
                .Setup(x => x.GetConfigurationJsonAsync("tenant@example.com", "S1", It.IsAny<CancellationToken>()))
                .ReturnsAsync("{\"TimeZoneIana\":\"UTC\"}");

            analyticsService
                .Setup(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedBusinessAnalyticsResult
                {
                    Success = true,
                    TenantName = "tenant@example.com",
                    StoreCode = "S1",
                    Disclaimer = "Collected amounts are sums of PaidNow for orders created during the selected period, not payments captured during that period.",
                    Snapshot = new BusinessAnalyticsSnapshot
                    {
                        TotalOrders = 20,
                        PendingOrders = 5,
                        AmountCollected = 1000m,
                        OutstandingAmount = 250m,
                        OrdersByStatus = new List<BusinessAnalyticsOrderStatusCount>
                        {
                            new BusinessAnalyticsOrderStatusCount { Status = "Received", Count = 2 }
                        },
                        TopServicesByPieceCount = new List<BusinessAnalyticsServicePieceCount>
                        {
                            new BusinessAnalyticsServicePieceCount { ServiceType = "Wash", PieceCount = 10 }
                        }
                    }
                });

            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("Total orders are 20 with 5 pending.");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Show total orders and pending orders for this month"),
                CancellationToken.None);

            Assert.Contains("20", result.Answer);
            Assert.Empty(result.Sources);

            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Never);
            analyticsService.Verify(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()), Times.Once);
            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task AnswerAsync_AnalyticsQuestion_UsesUtcFallbackWhenStoreTimezoneInvalid()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            storeConfigurationProvider
                .Setup(x => x.GetConfigurationJsonAsync("tenant@example.com", "S1", It.IsAny<CancellationToken>()))
                .ReturnsAsync("{\"TimeZoneIana\":\"Invalid/Zone\"}");

            analyticsService
                .Setup(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedBusinessAnalyticsResult
                {
                    Success = true,
                    TenantName = "tenant@example.com",
                    StoreCode = "S1",
                    Disclaimer = "d",
                    Snapshot = new BusinessAnalyticsSnapshot()
                });

            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("ok");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var _ = await service.AnswerAsync(
                new RagQuestionRequest("Dashboard summary today"),
                CancellationToken.None);

            analyticsService.Verify(x => x.GetScopedAnalyticsAsync(
                It.Is<BusinessAnalyticsQuery>(q => q.FromCreatedDateUtc.HasValue && q.ToCreatedDateUtc.HasValue),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task AnswerAsync_AnalyticsQuestion_Failure_ReturnsSafeUnavailableMessage()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            storeConfigurationProvider
                .Setup(x => x.GetConfigurationJsonAsync("tenant@example.com", "S1", It.IsAny<CancellationToken>()))
                .ReturnsAsync("{\"TimeZoneIana\":\"UTC\"}");

            analyticsService
                .Setup(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedBusinessAnalyticsResult
                {
                    Success = false,
                    Message = "failed"
                });

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Show business analytics for this week"),
                CancellationToken.None);

            Assert.Contains("Business analytics are currently unavailable", result.Answer);
            Assert.Empty(result.Sources);
            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task AnswerAsync_PendingAmountsQuestion_RoutesToBusinessAnalyticsOnly()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            storeConfigurationProvider
                .Setup(x => x.GetConfigurationJsonAsync("tenant@example.com", "S1", It.IsAny<CancellationToken>()))
                .ReturnsAsync("{\"TimeZoneIana\":\"UTC\"}");

            analyticsService
                .Setup(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedBusinessAnalyticsResult
                {
                    Success = true,
                    TenantName = "tenant@example.com",
                    StoreCode = "S1",
                    Disclaimer = "d",
                    Snapshot = new BusinessAnalyticsSnapshot
                    {
                        OutstandingAmount = 100m
                    }
                });

            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("Pending amounts summary.");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("pending amounts"),
                CancellationToken.None);

            Assert.Contains("Pending amounts", result.Answer);
            Assert.Empty(result.Sources);

            analyticsService.Verify(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()), Times.Once);
            customerInsightsService.Verify(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task AnswerAsync_CustomerPendingAmountsQuestion_RoutesToCustomerInsightsOnly()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            customerInsightsService
                .Setup(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedCustomerOutstandingBalancesResult
                {
                    Success = true,
                    TenantName = "tenant@example.com",
                    StoreCode = "S1",
                    Customers = new List<CustomerOutstandingBalanceItem>
                    {
                        new CustomerOutstandingBalanceItem
                        {
                            CustomerId = "C1",
                            CustomerName = "Customer 1",
                            OutstandingAmount = 250m,
                            OutstandingOrderCount = 2
                        }
                    }
                });

            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("Customer pending amounts summary.");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("customer pending amounts"),
                CancellationToken.None);

            Assert.Contains("Customer pending amounts", result.Answer);
            Assert.Empty(result.Sources);

            customerInsightsService.Verify(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()), Times.Once);
            analyticsService.Verify(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task AnswerAsync_CustomerInsightsQuestion_UsesCustomerInsightsOnly_NoRagOrPricing_AndLimitsTop10InPrompt()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            var rows = Enumerable.Range(1, 12)
                .Select(i => new CustomerOutstandingBalanceItem
                {
                    CustomerId = $"C{i}",
                    CustomerName = $"Customer {i}",
                    OutstandingAmount = 1000m - i,
                    OutstandingOrderCount = i
                })
                .ToList();

            customerInsightsService
                .Setup(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedCustomerOutstandingBalancesResult
                {
                    Success = true,
                    TenantName = "tenant@example.com",
                    StoreCode = "S1",
                    Customers = rows
                });

            IReadOnlyList<ChatMessage> capturedMessages = null;
            chatCompletion
                .Setup(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()))
                .Callback<IReadOnlyList<ChatMessage>, CancellationToken>((messages, _) => capturedMessages = messages)
                .ReturnsAsync("Top customer is Customer 1.");

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Show the top 10 customers with pending payments."),
                CancellationToken.None);

            Assert.Contains("Customer 1", result.Answer);
            Assert.Empty(result.Sources);

            var userPrompt = capturedMessages.Last(x => x.Role == "user").Content;
            Assert.Contains("CustomersReturned: 10", userPrompt);
            Assert.Contains("CustomerName: Customer 1", userPrompt);
            Assert.DoesNotContain("CustomerName: Customer 11", userPrompt);
            Assert.DoesNotContain("CustomerName: Customer 12", userPrompt);

            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerWithEvidenceAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Never);
            analyticsService.Verify(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
            customerInsightsService.Verify(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task AnswerAsync_CustomerInsightsQuestion_Failure_ReturnsSafeUnavailableMessage()
        {
            var ragService = new Mock<IRagService>(MockBehavior.Strict);
            var chatCompletion = new Mock<IChatCompletionService>(MockBehavior.Strict);
            var pricingService = new Mock<IScopedLaundryPricingService>(MockBehavior.Strict);
            var analyticsService = new Mock<IBusinessAnalyticsService>(MockBehavior.Strict);
            var customerInsightsService = new Mock<ICustomerInsightsService>(MockBehavior.Strict);
            var storeConfigurationProvider = new Mock<IStoreConfigurationProvider>(MockBehavior.Strict);
            var httpContextAccessor = CreateHttpContextAccessor("tenant@example.com", "S1");

            customerInsightsService
                .Setup(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ScopedCustomerOutstandingBalancesResult
                {
                    Success = false,
                    Message = "failed"
                });

            var service = new HybridAiAnswerService(
                ragService.Object,
                chatCompletion.Object,
                pricingService.Object,
                analyticsService.Object,
                customerInsightsService.Object,
                storeConfigurationProvider.Object,
                httpContextAccessor.Object);

            var result = await service.AnswerAsync(
                new RagQuestionRequest("Who has outstanding balances?"),
                CancellationToken.None);

            Assert.Contains("Customer insights are currently unavailable", result.Answer);
            Assert.Empty(result.Sources);

            chatCompletion.Verify(x => x.CompleteAsync(It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
            ragService.Verify(x => x.AnswerAsync(It.IsAny<RagQuestionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            pricingService.Verify(x => x.GetScopedPricesAsync(It.IsAny<CancellationToken>()), Times.Never);
            analyticsService.Verify(x => x.GetScopedAnalyticsAsync(It.IsAny<BusinessAnalyticsQuery>(), It.IsAny<CancellationToken>()), Times.Never);
            customerInsightsService.Verify(x => x.GetScopedOutstandingBalancesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        private static Mock<IHttpContextAccessor> CreateHttpContextAccessor(string tenantName, string storeCode)
        {
            var context = new DefaultHttpContext();
            context.Request.Headers["X-TenantName"] = tenantName;
            context.Request.Headers["X-StoreCode"] = storeCode;
            context.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim("tenantName", tenantName),
                new Claim("storeCodes", storeCode)
            }, "Test"));

            var accessor = new Mock<IHttpContextAccessor>(MockBehavior.Strict);
            accessor.SetupGet(x => x.HttpContext).Returns(context);
            return accessor;
        }
    }
}
