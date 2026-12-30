using System.Globalization;
using System.Numerics;
using Newtonsoft.Json.Linq;
using HololensHermes.Models;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class PlacementRequestTests
    {
        [Fact]
        public void Parse_ValidRequest_ReturnsFields()
        {
            var request = PlacementRequest.TryParse(JObject.Parse(
                "{\"placementRequest\":{\"direction\":\"to my right\",\"distanceMeters\":1.5," +
                "\"dimensionsMeters\":[1,2,3]}}"));

            Assert.NotNull(request);
            Assert.Equal("to my right", request.Direction);
            Assert.Equal(1.5f, request.DistanceMeters, 4);
            Assert.Equal(new Vector3(1, 2, 3), request.DimensionsMeters.Value);
        }

        [Fact]
        public void Parse_DecimalDoesNotDependOnCurrentCulture()
        {
            var original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                var request = PlacementRequest.TryParse(JObject.Parse(
                    "{\"placementRequest\":{\"direction\":\"right\",\"distanceMeters\":1.5," +
                    "\"dimensionsMeters\":[0.5,1.25,2]}}"));

                Assert.NotNull(request);
                Assert.Equal(1.5f, request.DistanceMeters, 4);
                Assert.Equal(new Vector3(0.5f, 1.25f, 2f), request.DimensionsMeters.Value);
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
            }
        }

        [Fact]
        public void Parse_MissingOrMalformed_ReturnsNull()
        {
            Assert.Null(PlacementRequest.TryParse(JObject.Parse("{}")));
            Assert.Null(PlacementRequest.TryParse(JObject.Parse("{\"placementRequest\":null}")));
            Assert.Null(PlacementRequest.TryParse(JObject.Parse("{\"placementRequest\":{\"direction\":\"right\"}}")));

            var zeroDistance = PlacementRequest.TryParse(JObject.Parse("{\"placementRequest\":{\"direction\":\"right\",\"distanceMeters\":0}}"));
            Assert.NotNull(zeroDistance);
            Assert.False(zeroDistance.IsValid);

            Assert.Null(PlacementRequest.TryParse(JObject.Parse("{\"placementRequest\":{\"direction\":\"right\",\"distanceMeters\":1,\"dimensionsMeters\":[1,2]}}")));
        }
    }
}