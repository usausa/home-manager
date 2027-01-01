namespace HomeManager.Domain;

using System.Text.Json.Nodes;

public sealed class AttributeJsonTests
{
    [Theory]
    [InlineData("[\"brightness\",\"onoff\"]", 2)]
    [InlineData("[]", 0)]
    public void StringArraysRemainStringArrays(string json, int count)
    {
        var values = Assert.IsType<string[]>(AttributeJson.ToValue(JsonNode.Parse(json)));
        Assert.Equal(count, values.Length);
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("[\"text\",1]")]
    [InlineData("[[\"inner\"],null]")]
    public void OtherArraysRemainObjectArrays(string json)
    {
        Assert.IsType<object[]>(AttributeJson.ToValue(JsonNode.Parse(json)));
    }
}
