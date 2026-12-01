using System;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class BasicFunctionalityTests
    {
        [Fact]
        public void StringOperations_Basic()
        {
            string text = "Hello World";
            Assert.Contains("Hello", text);
            Assert.Contains("World", text);
        }

        [Fact]
        public void MathOperations_Basic()
        {
            int result = 2 + 2;
            Assert.Equal(4, result);
        }

        [Fact]
        public void ObjectOperations_ReferenceEquality()
        {
            var obj1 = new object();
            var obj2 = new object();
            var obj3 = obj1;
            
            Assert.NotEqual(obj1, obj2);  // Different objects
            Assert.Equal(obj1, obj3);     // Same object
        }

        [Fact]
        public void ArrayOperations_Basic()
        {
            int[] numbers = { 1, 2, 3 };
            Assert.Equal(3, numbers.Length);
            Assert.Equal(3, numbers[2]);
        }
    }
}