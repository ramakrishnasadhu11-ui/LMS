using System.Collections.Generic;

namespace LMS.Master.DTO
{
    public class CustomerOrderHistorySummaryDto
    {
        public int TotalOrders { get; set; }

        public decimal TotalSpent { get; set; }

        public decimal PendingBalance { get; set; }

        public int DeliveredOrders { get; set; }
    }

    public class CustomerOrderHistoryStatusCountDto
    {
        public string Status { get; set; }

        public int Count { get; set; }
    }

    public class CustomerOrderHistoryResponseDto
    {
        public string StatusCode { get; set; }

        public string CustCode { get; set; }

        public List<LaundryOrderDto> Orders { get; set; } = new List<LaundryOrderDto>();

        public CustomerOrderHistorySummaryDto Summary { get; set; } = new CustomerOrderHistorySummaryDto();

        public List<CustomerOrderHistoryStatusCountDto> StatusCounts { get; set; } = new List<CustomerOrderHistoryStatusCountDto>();

        public int Page { get; set; }

        public int PageSize { get; set; }

        public int TotalCount { get; set; }

        public int TotalPages { get; set; }
    }
}
