using System;
using System.Numerics;
using HololensHermes.Localization;
using Xunit;

namespace HololensHermes.Tests
{
    public class LocalizationUnitTests
    {
        [Fact]
        public void LocalizationService_RegistersAndRetrievesStrings()
        {
            var service = new LocalizationService();
            service.Register("app.name", "HoloLens Hermes");
            
            Assert.Equal("HoloLens Hermes", service.GetString("app.name"));
        }

        [Fact]
        public void LocalizationService_ReturnsKeyForUnknownString()
        {
            var service = new LocalizationService();
            
            Assert.Equal("unknown.key", service.GetString("unknown.key"));
        }

        [Fact]
        public void LocalizedString_CreateWithKey_ReturnsKey()
        {
            var localized = LocalizedString.Create("test.key");
            
            Assert.Equal("test.key", localized.GetString());
        }

        [Fact]
        public void LocalizedString_WithNullValue_ReturnsKey()
        {
            var localized = LocalizedString.Create("test.key", null);
            
            Assert.Equal("test.key", localized.GetString());
        }

        [Fact]
        public void LocalizedString_WithEmptyValue_ReturnsKey()
        {
            var localized = LocalizedString.Create("test.key", "");
            
            Assert.Equal("test.key", localized.GetString());
        }

        [Fact]
        public void LocalizedString_WithFormat_AppliesArguments()
        {
            var localized = LocalizedString.Create("navigation.distance", "{0:m} meters to {1}");
            var result = localized.GetString(50.5, "Exit");
            
            Assert.Contains("50.5", result);
            Assert.Contains("Exit", result);
        }

        [Fact]
        public void LocalizationService_DifferentInstancesAreIndependent()
        {
            var service1 = new LocalizationService();
            var service2 = new LocalizationService();
            
            service1.Register("key", "Service1");
            service2.Register("key", "Service2");
            
            Assert.Equal("Service1", service1.GetString("key"));
            Assert.Equal("Service2", service2.GetString("key"));
        }

        [Fact]
        public void LocalizationService_SetCulture_AppliesToFormatting()
        {
            var service = new LocalizationService();
            service.Register("price", "Price: {0}");
            
            // Test with invariant culture
            service.SetCulture(System.Globalization.CultureInfo.InvariantCulture);
            var result1 = service.GetString("price", 12.34);
            Assert.Contains("12.34", result1);
        }

        [Fact]
        public void LocalizedString_Equals_ReturnsTrueForSameKey()
        {
            var a = LocalizedString.Create("test.key");
            var b = LocalizedString.Create("test.key");
            
            Assert.Equal(a, b);
        }

        [Fact]
        public void LocalizationService_Clear_RemovesAllRegistrations()
        {
            var service = new LocalizationService();
            service.Register("key1", "Value1");
            service.Register("key2", "Value2");
            
            service.Clear();
            
            Assert.Equal("key1", service.GetString("key1"));
            Assert.Equal("key2", service.GetString("key2"));
        }
    }
}