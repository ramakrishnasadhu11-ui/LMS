using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using LMSWebUI.Models.Customer;
using Xunit;

namespace LMSWebUI.Tests
{
    public class GarmentInspectionMetadataTests
    {
        [Fact]
        public void MultiplePieces_PreserveInspectionFieldsAndDefectProvenance()
        {
            var item = new LaundryOrderItemDto
            {
                ItemName = "Shirt",
                Quantity = 2,
                PieceDetails = new List<LaundryGarmentPieceDetailDto>
                {
                    new LaundryGarmentPieceDetailDto
                    {
                        PieceNo = 1,
                        OrderNo = "ORD-1001",
                        PieceId = "ORD-1001-P01",
                        BrandName = "Acme",
                        PrimaryColor = "Blue",
                        SecondaryColor = "White",
                        Pattern = "Striped",
                        ExistingDefects = "Loose button",
                        DefectRemarks = "Collar inspected at intake",
                        SpecialInstructions = "Cold wash",
                        BeforeInspectionPhoto = "https://cdn.test.local/intake/shirt-1-before.jpg",
                        StainLocation = "Left cuff",
                        InspectionNotes = "Minor ink mark near cuff seam",
                        InspectionResult = "Needs Attention",
                        AfterCleaningPhoto = "https://cdn.test.local/intake/shirt-1-after.jpg"
                    },
                    new LaundryGarmentPieceDetailDto
                    {
                        PieceNo = 2,
                        BrandName = "Other",
                        PrimaryColor = "Black"
                    }
                }
            };

            var roundTripped = JsonSerializer.Deserialize<LaundryOrderItemDto>(JsonSerializer.Serialize(item));

            Assert.Equal(2, roundTripped.PieceDetails.Count);
            Assert.Equal("ORD-1001", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).OrderNo);
            Assert.Equal("ORD-1001-P01", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).PieceId);
            Assert.Equal("Acme", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).BrandName);
            Assert.Equal("Loose button", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).ExistingDefects);
            Assert.Equal("Collar inspected at intake", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).DefectRemarks);
            Assert.Equal("https://cdn.test.local/intake/shirt-1-before.jpg", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).BeforeInspectionPhoto);
            Assert.Equal("Left cuff", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).StainLocation);
            Assert.Equal("Minor ink mark near cuff seam", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).InspectionNotes);
            Assert.Equal("Needs Attention", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).InspectionResult);
            Assert.Equal("https://cdn.test.local/intake/shirt-1-after.jpg", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).AfterCleaningPhoto);
            Assert.Equal("Black", roundTripped.PieceDetails.Single(x => x.PieceNo == 2).PrimaryColor);
        }

        [Fact]
        public void LegacyOrderWithoutInspectionMetadata_DeserializesSafely()
        {
            var order = JsonSerializer.Deserialize<LaundryOrderItemDto>("{\"ItemName\":\"Towel\",\"Quantity\":1}");

            Assert.NotNull(order);
            Assert.Empty(order.PieceDetails);
            Assert.Null(order.ExistingDefects);
            Assert.Null(order.SpecialInstructions);
            Assert.Null(order.PieceDetails.FirstOrDefault()?.PieceId);
            Assert.Null(order.PieceDetails.FirstOrDefault()?.InspectionNotes);
        }
    }
}
