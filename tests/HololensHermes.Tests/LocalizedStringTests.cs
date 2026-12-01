using System;
using HololensHermes.Localization;
using Xunit;

namespace HololensHermes.Tests
{
    public class LocalizedStringTests
    {
        [Fact]
        public void DefaultKey_ReturnsItself()
        {
            var key = "navigation.instruction.proceed";
            var localized = LocalizedString.Create(key);
            
            Assert.Equal(key, localized.GetString());
        }

        [Fact]
        public void EmptyValue_ReturnsItsKey()
        {
            var localized = LocalizedString.Create("test.key", "");
            
            Assert.Equal("test.key", localized.GetString());
        }

        [Fact]
        public void NullValue_ReturnsItsKey()
        {
            var localized = LocalizedString.Create("test.key", null);
            
            Assert.Equal("test.key", localized.GetString());
        }

        [Fact]
        public void WithFormat_AppliesArguments()
        {
            var localized = LocalizedString.Create("waypoint.reached", "You have reached {0}");
            var result = localized.GetString("Library Entrance");
            
            Assert.Equal("You have reached Library Entrance", result);
        }

        [Fact]
        public void WithMultipleFormats_AppliesAllArguments()
        {
            var localized = LocalizedString.Create("distance", "{0} meters to {1}");
            var result = localized.GetString("50", "Exit");
            
            Assert.Equal("50 meters to Exit", result);
        }

        [Fact]
        public void MultipleInstances_SameKeyAreEqual()
        {
            var a = LocalizedString.Create("test.key");
            var b = LocalizedString.Create("test.key");
            
            Assert.Equal(a, b);
        }
    }

    public class LocalizationServiceTests
    {
        [Fact]
        public void RegisterString_AddsToDictionary()
        {
            var service = new LocalizationService();
            service.Register("app.name", "HoloLens Hermes");
            
            Assert.Equal("HoloLens Hermes", service.GetString("app.name"));
        }

        [Fact]
        public void GetString_ForUnknownKey_ReturnsKey()
        {
            var service = new LocalizationService();
            
            Assert.Equal("unknown.key", service.GetString("unknown.key"));
        }

        [Fact]
        public void SetCulture_ChangesCurrentCulture_ForFormatting()
        {
            var service = new LocalizationService();
            service.Register("price", "Price: {0}");
            service.SetCulture(System.Globalization.CultureInfo.InvariantCulture);
            
            var result = service.GetString("price", 12.34);
            Assert.Contains("12.34", result);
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