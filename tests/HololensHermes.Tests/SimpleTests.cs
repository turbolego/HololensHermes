using System;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class BasicTests
    {
        [Fact]
        public void True_IsTrue()
        {
            Assert.True(true);
        }

        [Fact]
        public void NonNull_IsNotNull()
        {
            var obj = new object();
            Assert.NotNull(obj);
        }

        [Fact]
        public void StringContains()
        {
            var text = "Hello World";
            Assert.Contains("World", text);
        }
    }
}