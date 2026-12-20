using System.Collections.Generic;

namespace LMS.Master.DTO.AI
{
    public sealed class CustomerOutstandingBalanceItem
    {
        public string CustomerId { get; set; } = string.Empty;

        public string CustomerName { get; set; } = string.Empty;

        public decimal OutstandingAmount { get; set; }

        public int OutstandingOrderCount { get; set; }
    }

    public sealed class ScopedCustomerOutstandingBalancesResult
    {
        public bool Success { get; set; }

        public string Message { get; set; } = string.Empty;

        public string TenantName { get; set; } = string.Empty;

        public string StoreCode { get; set; } = string.Empty;

        public List<CustomerOutstandingBalanceItem> Customers { get; set; } = new List<CustomerOutstandingBalanceItem>();
    }
}
