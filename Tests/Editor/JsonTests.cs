using System.Collections.Generic;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class JsonTests
    {
        [Test]
        public void RoundTripsValues()
        {
            var source = new Dictionary<string, object>
            {
                ["text"] = "日本語 \"quoted\" \\ \n \u2028 \U0001F600", ["number"] = long.MaxValue, ["flag"] = true, ["none"] = null,
                ["list"] = new List<object> { 1L, "a", new Dictionary<string, object>() },
            };
            foreach (var indent in new[] { false, true })
            {
                var copy = Json.ParseObject(Json.Serialize(source, indent));
                Assert.That(copy.GetString("text"), Is.EqualTo(source["text"]));
                Assert.That(copy.GetLong("number"), Is.EqualTo(long.MaxValue));
                Assert.That(copy["flag"], Is.EqualTo(true));
                Assert.That(copy.ContainsKey("none") && copy["none"] == null);
                Assert.That(copy.GetList("list").Count, Is.EqualTo(3));
            }
        }

        [TestCase("")]
        [TestCase("{")]
        [TestCase("{\"a\":1,}")]
        [TestCase("{\"a\":1} x")]
        [TestCase("{a:1}")]
        [TestCase("{\"a\":01}")]
        [TestCase("{\"a\":\"\\x\"}")]
        [TestCase("[1]")]
        [TestCase("null")]
        public void RejectsInvalidDocuments(string text) => Assert.Throws<JsonFormatException>(() => Json.ParseObject(text));

        [Test]
        public void RejectsDeepNestingWithoutOverflow() =>
            Assert.Throws<JsonFormatException>(() => Json.Parse(new string('[', 100_000)));
    }
}
