using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Interfaces
{
    public interface IInspectionNotificationDataReader
    {
        Task<InspectionNotificationData> GetAsync(string tenantName, string storeCode, string orderNo, CancellationToken cancellationToken = default);
    }

    public sealed class InspectionNotificationData
    {
        public string OrderNo { get; set; }
        public string StoreName { get; set; }
        public DateTime? OrderDate { get; set; }
        public string CustomerName { get; set; }
        public string ServiceType { get; set; }
        public int TotalGarmentCount { get; set; }
        public string CustomerReference { get; set; }
        public IReadOnlyList<InspectionGarmentData> Garments { get; set; } = new List<InspectionGarmentData>();
    }

    public sealed class InspectionGarmentData
    {
        public int PieceNo { get; set; }
        public string ServiceType { get; set; }
        public string Category { get; set; }
        public string ItemName { get; set; }
        public string TagNo { get; set; }
        public string BrandName { get; set; }
        public string PrimaryColor { get; set; }
        public string SecondaryColor { get; set; }
        public string Pattern { get; set; }
        public string ExistingDefects { get; set; }
        public string DefectRemarks { get; set; }
        public string SpecialInstructions { get; set; }
    }
}
