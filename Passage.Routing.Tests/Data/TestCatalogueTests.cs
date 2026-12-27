using System.Reflection;
using Xunit;

namespace Passage.Routing.Tests;

[Trait("Category", "Data")]
public sealed class TestCatalogueTests
{
    [Trait("Suite", "Data")]
    [Fact]
    public void Each_test_has_one_primary_category_and_one_execution_suite()
    {
        string[] categories = ["Unit", "Contracts", "Data", "Infrastructure", "Routing", "Geography", "Ports"];
        foreach (var type in GetType().Assembly.GetTypes())
        {
            foreach (var method in type.GetMethods().Where(method => method.IsDefined(typeof(FactAttribute), true)))
            {
                var traits = type.CustomAttributes
                    .Concat(method.CustomAttributes)
                    .Where(attribute => attribute.AttributeType == typeof(TraitAttribute))
                    .Select(attribute => (Name: (string)attribute.ConstructorArguments[0].Value!,
                        Value: (string)attribute.ConstructorArguments[1].Value!)).ToArray();
                var category = Assert.Single(traits, t => t.Name == "Category").Value;
                Assert.Contains(category, categories);
                var suite = Assert.Single(traits, t => t.Name == "Suite").Value;
                Assert.True(suite == category || suite == "Exceptions", method.Name);
            }
        }
    }
}
