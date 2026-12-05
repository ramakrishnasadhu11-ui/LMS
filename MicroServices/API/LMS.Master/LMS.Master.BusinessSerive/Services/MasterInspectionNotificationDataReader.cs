using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Services
{
    public sealed class MasterInspectionNotificationDataReader : IInspectionNotificationDataReader
    {
        private readonly MasterDbContext _db;

        public MasterInspectionNotificationDataReader(MasterDbContext db)
        {
            _db = db;
        }

        public async Task<InspectionNotificationData> GetAsync(string tenantName, string storeCode, string orderNo, CancellationToken cancellationToken = default)
        {
            var order = await _db.LaundryOrders.AsNoTracking().FirstOrDefaultAsync(x =>
                x.TenantName == tenantName && x.StoreCode == storeCode && x.OrderNo == orderNo, cancellationToken);
            if (order == null) return null;

            var items = await _db.LaundryOrderItems.AsNoTracking().Where(x =>
                x.TenantName == tenantName && x.StoreCode == storeCode && x.OrderNo == orderNo)
                .OrderBy(x => x.PieceNo)
                .ToListAsync(cancellationToken);

            return new InspectionNotificationData
            {
                OrderNo = order.OrderNo,
                StoreName = order.StoreCode,
                OrderDate = order.CreatedDate,
                CustomerName = order.CustomerName,
                ServiceType = order.ServiceType,
                TotalGarmentCount = items.Count,
                CustomerReference = string.IsNullOrWhiteSpace(order.CustCode) ? order.CustomerName : order.CustCode,
                Garments = items.Select(x => new InspectionGarmentData
                {
                    PieceNo = x.PieceNo,
                    ServiceType = x.ServiceType,
                    Category = x.Category,
                    ItemName = x.ItemName,
                    TagNo = x.TagNo,
                    BrandName = x.BrandName,
                    PrimaryColor = x.PrimaryColor,
                    SecondaryColor = x.SecondaryColor,
                    Pattern = x.Pattern,
                    ExistingDefects = x.ExistingDefects,
                    DefectRemarks = x.DefectRemarks,
                    SpecialInstructions = x.SpecialInstructions
                }).ToList()
            };
        }
    }
}
