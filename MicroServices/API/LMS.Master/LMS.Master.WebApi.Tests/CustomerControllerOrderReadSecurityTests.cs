using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using LMS.Master.Utilities;
using LMS.Master.WebApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using System.Collections.Generic;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class CustomerControllerOrderReadSecurityTests
    {
        [Fact]
        public async Task GetLaundryOrders_StoreUserWithAssignedStore_UsesAuthenticatedScope()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            customer.Setup(x => x.GetLaundryOrders("tenant@example.com", "S1", "C1"))
                .ReturnsAsync(ActionSet.ActionReturnType(HttpStatusCode.OK, new LaundryOrderResponseDto { StatusCode = "200" }));

            var controller = CreateController(customer.Object, "StoreUser", "tenant@example.com", "S1");

            var result = await controller.GetLaundryOrders("tenant@example.com", "S1", "C1");

            Assert.Equal(StatusCodes.Status200OK, Assert.IsType<ObjectResult>(result).StatusCode);
            customer.VerifyAll();
        }

        [Fact]
        public async Task GetStoreLaundryOrders_StoreUserWithAssignedStore_UsesAuthenticatedScope()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            customer.Setup(x => x.GetStoreLaundryOrders("tenant@example.com", "S1", "Received", "ORD-1"))
                .ReturnsAsync(ActionSet.ActionReturnType(HttpStatusCode.OK, new LaundryOrderResponseDto { StatusCode = "200" }));

            var controller = CreateController(customer.Object, "StoreUser", "tenant@example.com", "S1");

            var result = await controller.GetStoreLaundryOrders("tenant@example.com", "S1", "Received", "ORD-1");

            Assert.Equal(StatusCodes.Status200OK, Assert.IsType<ObjectResult>(result).StatusCode);
            customer.VerifyAll();
        }

        [Fact]
        public async Task GetLaundryOrders_StoreUserWithAnotherStore_ReturnsBadRequestWithoutServiceCall()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            var controller = CreateController(customer.Object, "StoreUser", "tenant@example.com", "S1");

            var result = await controller.GetLaundryOrders("tenant@example.com", "S2", "C1");

            AssertScopeRejected(result, "Unauthorized store access.");
            customer.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetStoreOrderMetrics_StoreUserWithAssignedStore_UsesAuthenticatedScopeAndBoundaries()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            customer.Setup(x => x.GetStoreOrderMetrics(
                    "tenant@example.com",
                    "S1",
                    new System.DateTime(2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc),
                    new System.DateTime(2026, 1, 2, 0, 0, 0, System.DateTimeKind.Utc)))
                .ReturnsAsync(ActionSet.ActionReturnType(HttpStatusCode.OK, new StoreOrderMetricsDto
                {
                    TotalOrders = 5,
                    ReceivedOrders = 1,
                    ProcessingOrders = 1,
                    ReadyOrders = 1,
                    DeliveredOrders = 2,
                    PendingPaymentCount = 1,
                    PendingPaymentAmount = 25m,
                    TodaysOrders = 2
                }));

            var controller = CreateController(customer.Object, "StoreUser", "tenant@example.com", "S1");

            var result = await controller.GetStoreOrderMetrics(
                "tenant@example.com",
                "S1",
                new System.DateTime(2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc),
                new System.DateTime(2026, 1, 2, 0, 0, 0, System.DateTimeKind.Utc));

            Assert.Equal(StatusCodes.Status200OK, Assert.IsType<ObjectResult>(result).StatusCode);
            customer.VerifyAll();
        }

        [Fact]
        public async Task GetStoreOrderMetrics_StoreUserWithAnotherStore_ReturnsBadRequestWithoutServiceCall()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            var controller = CreateController(customer.Object, "StoreUser", "tenant@example.com", "S1");

            var result = await controller.GetStoreOrderMetrics("tenant@example.com", "S2");

            AssertScopeRejected(result, "Unauthorized store access.");
            customer.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetStoreOrderMetrics_SuperAdmin_DoesNotBypassStrictTenantStoreAuthorization()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            var controller = CreateController(customer.Object, "SuperAdmin", null, null);

            var result = await controller.GetStoreOrderMetrics("tenant@example.com", "S1");

            AssertScopeRejected(result, "Tenant/store scope claims are required for this operation.");
            customer.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetStoreLaundryOrders_StoreUserWithAnotherTenant_ReturnsBadRequestWithoutServiceCall()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            var controller = CreateController(customer.Object, "StoreUser", "tenant@example.com", "S1");

            var result = await controller.GetStoreLaundryOrders("other@example.com", "S1");

            AssertScopeRejected(result, "Unauthorized tenant access.");
            customer.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetLaundryOrders_SuperAdmin_CanReadExplicitTenantStore()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            customer.Setup(x => x.GetLaundryOrders("other@example.com", "S9", "C1"))
                .ReturnsAsync(ActionSet.ActionReturnType(HttpStatusCode.OK, new LaundryOrderResponseDto { StatusCode = "200" }));

            var controller = CreateController(customer.Object, "SuperAdmin", null, null);

            var result = await controller.GetLaundryOrders("other@example.com", "S9", "C1");

            Assert.Equal(StatusCodes.Status200OK, Assert.IsType<ObjectResult>(result).StatusCode);
            customer.VerifyAll();
        }

        [Fact]
        public async Task GetStoreLaundryOrders_SuperAdmin_CanReadExplicitTenantStore()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            customer.Setup(x => x.GetStoreLaundryOrders("other@example.com", "S9", null, null))
                .ReturnsAsync(ActionSet.ActionReturnType(HttpStatusCode.OK, new LaundryOrderResponseDto { StatusCode = "200" }));

            var controller = CreateController(customer.Object, "SuperAdmin", null, null);

            var result = await controller.GetStoreLaundryOrders("other@example.com", "S9");

            Assert.Equal(StatusCodes.Status200OK, Assert.IsType<ObjectResult>(result).StatusCode);
            customer.VerifyAll();
        }

        [Fact]
        public async Task GetTaxConfiguration_SuperAdmin_DoesNotBypassStrictTenantStoreAuthorization()
        {
            var customer = new Mock<ICustomer>(MockBehavior.Strict);
            var controller = CreateController(customer.Object, "SuperAdmin", null, null);

            var result = await controller.GetTaxConfiguration("tenant@example.com", "S1");

            var forbidden = Assert.IsType<ObjectResult>(result);
            Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
            Assert.Equal("Tenant/store scope claims are required for this operation.", forbidden.Value);
            customer.VerifyNoOtherCalls();
        }

        private static void AssertScopeRejected(ActionResult result, string message)
        {
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
            Assert.Equal(message, badRequest.Value);
        }

        private static CustomerController CreateController(ICustomer customerService, string role, string tenantName, string storeCode)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Role, role)
            };

            if (tenantName != null)
            {
                claims.Add(new Claim("tenantName", tenantName));
            }

            if (storeCode != null)
            {
                claims.Add(new Claim("storeCodes", storeCode));
            }

            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "testAuth"))
            };

            return new CustomerController(customerService)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = httpContext
                }
            };
        }
    }
}
