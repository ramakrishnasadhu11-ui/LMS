using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LMSClientFactory.Helper;
using LMSWebUI.Controllers;
using LMSWebUI.Models.Customer;
using LMSWebUI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using RestSharp;
using Xunit;

namespace LMSWebUI.Tests
{
    public class CustomerOrderHistoryProxyTests
    {
        [Fact]
        public async Task GetCustomerOrderHistory_ForwardsAuthenticatedScopeCustomerAndFilters_WithoutBrowserScopeValues()
        {
            var api = new RecordingCustomerApiClient
            {
                Response = new CustomerOrderHistoryResponseDto
                {
                    CustCode = "C-42",
                    Page = 2,
                    PageSize = 20,
                    TotalCount = 1,
                    TotalPages = 1,
                    Orders = new List<LaundryOrderDto> { new LaundryOrderDto { OrderNo = "ORD-1" } },
                    Summary = new CustomerOrderHistorySummaryDto { TotalOrders = 1, TotalSpent = 125m },
                    StatusCounts = new List<CustomerOrderHistoryStatusCountDto>
                    {
                        new CustomerOrderHistoryStatusCountDto { Status = "Delivered", Count = 1 }
                    }
                }
            };
            var controller = CreateController(api);
            AttachSession(controller, "tenant@example.com", "STORE-1");

            var result = await controller.GetCustomerOrderHistory(
                " C-42 ", 2, 20, " Delivered ", " shirt ", "2026-01-05", "2026-01-31");

            var payload = JObject.FromObject(((JsonResult)result).Value);
            Assert.Equal(true, payload.Value<bool>("success"));
            Assert.Equal("C-42", payload.Value<string>("customerCode"));
            Assert.Equal(1, payload.Value<int>("totalCount"));
            Assert.Equal("ORD-1", payload["orders"]![0]! ["orderNo"]?.Value<string>() ?? payload["orders"]![0]! ["OrderNo"]?.Value<string>());

            Assert.Equal("/GetCustomerOrderHistory", api.LastUrl);
            Assert.Equal(Method.GET, api.LastMethod);
            Assert.Equal("tenant@example.com", api.Query["tenantName"]);
            Assert.Equal("STORE-1", api.Query["storeCode"]);
            Assert.Equal("C-42", api.Query["custCode"]);
            Assert.Equal("2", api.Query["page"]);
            Assert.Equal("20", api.Query["pageSize"]);
            Assert.Equal("Delivered", api.Query["status"]);
            Assert.Equal("shirt", api.Query["searchText"]);
            Assert.Equal("2026-01-05", api.Query["fromDate"]);
            Assert.Equal("2026-01-31", api.Query["toDate"]);
            Assert.DoesNotContain("timezone", api.Query.Keys, StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_UsesSafePageAndPreservesDateAndFilterParameters()
        {
            var api = new RecordingCustomerApiClient { Response = new CustomerOrderHistoryResponseDto() };
            var controller = CreateController(api);
            AttachSession(controller, "tenant", "store");

            await controller.GetCustomerOrderHistory("C-1", 0, 50, "Pending", "name", null, null);

            Assert.Equal("1", api.Query["page"]);
            Assert.Equal("50", api.Query["pageSize"]);
            Assert.Equal("Pending", api.Query["status"]);
            Assert.Equal("name", api.Query["searchText"]);
            Assert.Equal(string.Empty, api.Query["fromDate"]);
            Assert.Equal(string.Empty, api.Query["toDate"]);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_ReturnsSessionExpiredWithoutCallingApi()
        {
            var api = new RecordingCustomerApiClient();
            var controller = CreateController(api);
            AttachSession(controller, null, null);

            var result = await controller.GetCustomerOrderHistory("C-1");

            var payload = JObject.FromObject(((JsonResult)result).Value);
            Assert.False(payload.Value<bool>("success"));
            Assert.Contains("Session expired", payload.Value<string>("message"));
            Assert.Null(api.LastUrl);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_ReturnsSelectionErrorWithoutCallingApi()
        {
            var api = new RecordingCustomerApiClient();
            var controller = CreateController(api);
            AttachSession(controller, "tenant", "store");

            var result = await controller.GetCustomerOrderHistory("  ");

            var payload = JObject.FromObject(((JsonResult)result).Value);
            Assert.False(payload.Value<bool>("success"));
            Assert.Contains("select a customer", payload.Value<string>("message"), StringComparison.OrdinalIgnoreCase);
            Assert.Null(api.LastUrl);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_ReturnsApiErrorWhenClientThrows()
        {
            var api = new RecordingCustomerApiClient { Exception = new InvalidOperationException("API unavailable") };
            var controller = CreateController(api);
            AttachSession(controller, "tenant", "store");

            var result = await controller.GetCustomerOrderHistory("C-1");

            var payload = JObject.FromObject(((JsonResult)result).Value);
            Assert.False(payload.Value<bool>("success"));
            Assert.Equal("Unable to load customer order history.", payload.Value<string>("message"));
        }

        [Fact]
        public async Task GetCustomerOrderHistory_AppliesCanceledStatusFilterBeforePaginationAndCounting()
        {
            var api = new RecordingCustomerApiClient
            {
                Response = new CustomerOrderHistoryResponseDto
                {
                    CustCode = "C-42",
                    Page = 1,
                    PageSize = 10,
                    TotalCount = 20,
                    TotalPages = 2,
                    Orders = new List<LaundryOrderDto>
                    {
                        new LaundryOrderDto { OrderNo = "R-1", Status = "Received" },
                        new LaundryOrderDto { OrderNo = "C-1", Status = "Cancelled" },
                        new LaundryOrderDto { OrderNo = "C-2", Status = "Canceled" }
                    }
                }
            };

            var controller = CreateController(api);
            AttachSession(controller, "tenant", "store");

            var result = await controller.GetCustomerOrderHistory("C-42", 1, 10, "Canceled", null, null, null);

            var payload = JObject.FromObject(((JsonResult)result).Value);
            var orders = payload["orders"] as JArray;

            Assert.NotNull(orders);
            Assert.Equal(2, orders.Count);
            Assert.Equal(2, payload.Value<int>("totalCount"));
            Assert.Equal(1, payload.Value<int>("totalPages"));
            Assert.DoesNotContain(orders, item => string.Equals(item["status"]?.Value<string>(), "Received", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task GetCustomerOrderHistory_ReturnsEmptyOrdersWhenNoCanceledOrdersExist()
        {
            var api = new RecordingCustomerApiClient
            {
                Response = new CustomerOrderHistoryResponseDto
                {
                    CustCode = "C-42",
                    Page = 1,
                    PageSize = 10,
                    TotalCount = 20,
                    TotalPages = 2,
                    Orders = new List<LaundryOrderDto>
                    {
                        new LaundryOrderDto { OrderNo = "R-1", Status = "Received" },
                        new LaundryOrderDto { OrderNo = "R-2", Status = "Received" }
                    }
                }
            };

            var controller = CreateController(api);
            AttachSession(controller, "tenant", "store");

            var result = await controller.GetCustomerOrderHistory("C-42", 1, 10, "Canceled", null, null, null);

            var payload = JObject.FromObject(((JsonResult)result).Value);
            var orders = payload["orders"] as JArray;

            Assert.NotNull(orders);
            Assert.Empty(orders);
            Assert.Equal(0, payload.Value<int>("totalCount"));
            Assert.Equal(0, payload.Value<int>("totalPages"));
        }

        [Fact]
        public async Task GetCustomerOrderHistory_PreservesApiPaginationWhenStatusFilterNotRequested()
        {
            var api = new RecordingCustomerApiClient
            {
                Response = new CustomerOrderHistoryResponseDto
                {
                    CustCode = "C-42",
                    Page = 1,
                    PageSize = 10,
                    TotalCount = 20,
                    TotalPages = 2,
                    Orders = new List<LaundryOrderDto>
                    {
                        new LaundryOrderDto { OrderNo = "R-1", Status = "Received" },
                        new LaundryOrderDto { OrderNo = "R-2", Status = "Processing" }
                    }
                }
            };

            var controller = CreateController(api);
            AttachSession(controller, "tenant", "store");

            var result = await controller.GetCustomerOrderHistory("C-42", 1, 10, null, null, null, null);

            var payload = JObject.FromObject(((JsonResult)result).Value);
            var orders = payload["orders"] as JArray;

            Assert.NotNull(orders);
            Assert.Equal(2, orders.Count);
            Assert.Equal(20, payload.Value<int>("totalCount"));
            Assert.Equal(2, payload.Value<int>("totalPages"));
            Assert.Equal(1, payload.Value<int>("page"));
            Assert.Equal(10, payload.Value<int>("pageSize"));
        }

        [Fact]
        public void CustomerOrderHistoryScript_PreservesSelectionAndInvoiceHandlers_AndContainsRequiredGuards()
        {
            var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "LMSWebUI", "Views", "Dashboard", "Index.cshtml"));
            var view = File.ReadAllText(path);

            Assert.Contains("initializeCustomerOrderHistoryApi", view, StringComparison.Ordinal);
            Assert.Contains("if (sequence !== requestSequence || state.code !== apiText(selectedDashboardCustomer.code).trim()) return;", view, StringComparison.Ordinal);
            Assert.Contains("state.page = 1;", view, StringComparison.Ordinal);
            Assert.Contains("data-customer-history-status", view, StringComparison.Ordinal);
            Assert.Contains("apiEscape(message)", view, StringComparison.Ordinal);
            Assert.Contains("apiEscape(status)", view, StringComparison.Ordinal);
            Assert.Contains("loadDashboardCustomerOrders(value, {", view, StringComparison.Ordinal);
            Assert.Contains("triggerInvoiceReferenceLookup", view, StringComparison.Ordinal);
            Assert.Contains("customerOrderHistoryApiPanel", view, StringComparison.Ordinal);
        }

        private static DashboardController CreateController(RecordingCustomerApiClient api)
            => new DashboardController(
                new EmptyLoginApiClient(),
                api,
                new ConfigurationBuilder().Build(),
                NullLogger<DashboardController>.Instance,
                new TestWebHostEnvironment());

        private static void AttachSession(Controller controller, string tenantName, string tenantStore)
        {
            var context = new DefaultHttpContext();
            var session = new TestSession();
            if (tenantName != null) session.Set("TenantName", Encoding.UTF8.GetBytes(tenantName));
            if (tenantStore != null) session.Set("TenantStore", Encoding.UTF8.GetBytes(tenantStore));
            context.Features.Set<ISessionFeature>(new TestSessionFeature { Session = session });
            controller.ControllerContext = new ControllerContext { HttpContext = context };
        }

        private sealed class RecordingCustomerApiClient : ICustomerApiClient
        {
            public CustomerOrderHistoryResponseDto Response { get; set; } = new CustomerOrderHistoryResponseDto();
            public Exception Exception { get; set; }
            public string LastUrl { get; private set; }
            public Method LastMethod { get; private set; }
            public Dictionary<string, string> Query { get; private set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public Task<T> SendRequestAsync<T>(string requestUrl, Dictionary<string, string> queryParams, Method method) where T : new()
            {
                LastUrl = requestUrl;
                LastMethod = method;
                Query = queryParams == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(queryParams, StringComparer.OrdinalIgnoreCase);
                if (Exception != null) throw Exception;
                if (typeof(T) == typeof(CustomerOrderHistoryResponseDto)) return Task.FromResult((T)(object)Response);
                return Task.FromResult(new T());
            }

            public Task<T> SendRequestAsync<T>(string requestUrl, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, object model, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, List<Parameter> parameters, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, object model, Dictionary<string, string> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, List<KeyValuePair<string, string>> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestForZippedAsync<T>(string requestUrl, List<KeyValuePair<string, string>> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, object model, List<KeyValuePair<string, string>> queryParams, Method method) where T : new() => Task.FromResult(new T());
        }

        private sealed class EmptyLoginApiClient : ILoginApiClient
        {
            public Task<T> SendRequestAsync<T>(string requestUrl, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, object model, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, List<Parameter> parameters, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, Dictionary<string, string> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, object model, Dictionary<string, string> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, List<KeyValuePair<string, string>> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestForZippedAsync<T>(string requestUrl, List<KeyValuePair<string, string>> queryParams, Method method) where T : new() => Task.FromResult(new T());
            public Task<T> SendRequestAsync<T>(string requestUrl, object model, List<KeyValuePair<string, string>> queryParams, Method method) where T : new() => Task.FromResult(new T());
        }

        private sealed class TestSession : ISession
        {
            private readonly Dictionary<string, byte[]> values = new Dictionary<string, byte[]>();
            public bool IsAvailable => true;
            public string Id { get; } = Guid.NewGuid().ToString();
            public IEnumerable<string> Keys => values.Keys;
            public void Clear() => values.Clear();
            public Task CommitAsync(System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task LoadAsync(System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;
            public void Remove(string key) => values.Remove(key);
            public void Set(string key, byte[] value) => values[key] = value;
            public bool TryGetValue(string key, out byte[] value) => values.TryGetValue(key, out value);
        }

        private sealed class TestSessionFeature : ISessionFeature
        {
            public ISession Session { get; set; }
        }

        private sealed class TestWebHostEnvironment : IWebHostEnvironment
        {
            public string EnvironmentName { get; set; } = "Test";
            public string ApplicationName { get; set; } = "LMSWebUI.Tests";
            public string WebRootPath { get; set; } = AppContext.BaseDirectory;
            public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; }
            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
            public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; }
        }
    }
}
