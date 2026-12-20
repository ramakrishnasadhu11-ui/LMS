using System;
using System.Collections.Generic;

namespace LMS.Master.DTO.AI
{
    public sealed class BusinessAnalyticsQuery
    {
        public DateTime? FromCreatedDateUtc { get; set; }

        public DateTime? ToCreatedDateUtc { get; set; }
    }

    public sealed class BusinessAnalyticsOrderStatusCount
    {
        public string Status { get; set; } = string.Empty;

        public int Count { get; set; }
    }

    public sealed class BusinessAnalyticsServicePieceCount
    {
        public string ServiceType { get; set; } = string.Empty;

        public int PieceCount { get; set; }
    }

    public sealed class BusinessAnalyticsSnapshot
    {
        public int TotalOrders { get; set; }

        public int PendingOrders { get; set; }

        public decimal AmountCollected { get; set; }

        public decimal OutstandingAmount { get; set; }

        public List<BusinessAnalyticsOrderStatusCount> OrdersByStatus { get; set; } = new List<BusinessAnalyticsOrderStatusCount>();

        public List<BusinessAnalyticsServicePieceCount> TopServicesByPieceCount { get; set; } = new List<BusinessAnalyticsServicePieceCount>();
    }

    public sealed class ScopedBusinessAnalyticsResult
    {
        public bool Success { get; set; }

        public string Message { get; set; } = string.Empty;

        public string TenantName { get; set; } = string.Empty;

        public string StoreCode { get; set; } = string.Empty;

        public DateTime? FromCreatedDateUtc { get; set; }

        public DateTime? ToCreatedDateUtc { get; set; }

        public string Disclaimer { get; set; } = string.Empty;

        public BusinessAnalyticsSnapshot Snapshot { get; set; } = new BusinessAnalyticsSnapshot();
    }
}
