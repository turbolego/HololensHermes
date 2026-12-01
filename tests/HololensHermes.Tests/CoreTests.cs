using System;
using System.Numerics;
using HololensHermes.Relay;
using Xunit;

namespace HololensHermes.Tests
{
    public class CoreTests
    {
        [Fact]
        public void TurnBridgeConstants_AreValid()
        {
            // Test that the constants are within expected ranges
            Assert.True(HololensHermes.Relay.TurnBridge.MaxPhotoBytes > 0);
            Assert.True(HololensHermes.Relay.TurnBridge.MaxVoiceBytes > 0);
            Assert.True(HololensHermes.Relay.TurnBridge.MaxReplyBytes > 0);
        }

        [Fact]
        public void TurnMetadata_Properties_ExposeCorrectly()
        {
            var correlationId = Guid.NewGuid();
            var metadata = new TurnMetadata(correlationId, "Text", "Test message", "image/jpeg", 1024);
            
            Assert.Equal(correlationId, metadata.CorrelationId);
            Assert.Equal("Text", metadata.Type);
            Assert.Equal("Test message", metadata.Text);
            Assert.Equal("image/jpeg", metadata.MediaType);
            Assert.Equal(1024, metadata.MediaBytes);
        }

        [Fact]
        public void TurnBridge_Disposal_Works()
        {
            var bridge = new TurnBridge(new Uri("https://example.com"), "token");
            Assert.NotNull(bridge);
            
            // Disposal should not throw
            bridge.Dispose();
        }
    }
}