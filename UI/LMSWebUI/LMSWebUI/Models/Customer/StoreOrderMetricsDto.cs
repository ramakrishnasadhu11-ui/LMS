namespace LMSWebUI.Models.Customer
{
    public class StoreOrderMetricsDto
    {
        public int TotalOrders { get; set; }
        public int ReceivedOrders { get; set; }
        public int ProcessingOrders { get; set; }
        public int ReadyOrders { get; set; }
        public int DeliveredOrders { get; set; }
        public int PendingPaymentCount { get; set; }
        public decimal PendingPaymentAmount { get; set; }
        public int TodaysOrders { get; set; }
        public decimal AdvanceUsedToday { get; set; }
        public decimal AmountCollectedToday { get; set; }
        public decimal CashCollectedToday { get; set; }
        public decimal UpiCollectedToday { get; set; }
        public decimal CardCollectedToday { get; set; }
    }
}
