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
                        BrandName = "Acme",
                        PrimaryColor = "Blue",
                        SecondaryColor = "White",
                        Pattern = "Striped",
                        ExistingDefects = "Loose button",
                        DefectRemarks = "Collar inspected at intake",
                        SpecialInstructions = "Cold wash"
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
            Assert.Equal("Acme", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).BrandName);
            Assert.Equal("Loose button", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).ExistingDefects);
            Assert.Equal("Collar inspected at intake", roundTripped.PieceDetails.Single(x => x.PieceNo == 1).DefectRemarks);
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
        }
    }
}
