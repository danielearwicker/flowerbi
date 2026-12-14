namespace FlowerBI.Engine.Tests;

using System.Linq;
using FlowerBI.Engine.JsonModels;
using FluentAssertions;
using Xunit;

// Fact and Dim are related many-to-many through Bridge. Summary is an unrelated table that also
// happens to link Dim to Unit. A query naming Fact, Dim and Unit is fully connected by Bridge, so
// Summary must not be joined as well: as an inner join it drops every Dim with no Summary row and
// repeats the rest once per Summary row.
public class BridgeRouteTests
{
    private static Schema BridgedSchema(
        bool bridgeHasUnit,
        bool summaryBeforeBridge = false,
        bool associative = true
    )
    {
        var bridge = $"""
              Bridge:
                columns:
            {(bridgeHasUnit ? "      UnitId: [Unit]\n" : "")}      FactId: [Fact]
                  DimId: [Dim]
            {(associative ? "    associative: [FactId, DimId]" : "")}
            """;

        const string summary = """
              Summary:
                columns:
                  UnitId: [Unit]
                  DimId: [Dim]
                  Total: [decimal]
            """;

        return Schema.FromYaml(
            $"""
            schema: Shop
            tables:
              Unit:
                id:
                  Id: [int]
                columns:
                  Label: [string]
              Fact:
                id:
                  Id: [int]
                columns:
                  UnitId: [Unit]
              Dim:
                id:
                  Id: [int]
                columns:
                  Name: [string]
            {(summaryBeforeBridge ? summary : bridge)}
            {(summaryBeforeBridge ? bridge : summary)}
            """
        );
    }

    private static readonly FilterJson UnitFilter = new()
    {
        Column = "Unit.Id",
        Operator = "=",
        Value = 1,
    };

    private static string[] RequiredTables(Schema schema, QueryJson query) =>
        new Query(query, schema)
            .GetRequiredTables([])
            .Select(t => t.RefName)
            .OrderBy(n => n)
            .ToArray();

    private static QueryJson FactsByDim(params FilterJson[] filters) =>
        new()
        {
            Select = ["Dim.Name"],
            Aggregations =
            [
                new AggregationJson
                {
                    Column = "Fact.Id",
                    Function = AggregationType.CountDistinct,
                },
            ],
            Filters = filters.ToList(),
        };

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void BridgeBetweenNamedTablesIsTheOnlyRoute(bool bridgeHasUnit, bool summaryBeforeBridge)
    {
        var schema = BridgedSchema(bridgeHasUnit, summaryBeforeBridge);

        RequiredTables(schema, FactsByDim(UnitFilter))
            .Should()
            .Equal("Bridge", "Dim", "Fact", "Unit");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RouteDoesNotDependOnWhichTableTheQueryNamesFirst(bool bridgeHasUnit)
    {
        var schema = BridgedSchema(bridgeHasUnit);

        var filteredToOneDim = new QueryJson
        {
            Aggregations =
            [
                new AggregationJson
                {
                    Column = "Fact.Id",
                    Function = AggregationType.CountDistinct,
                },
            ],
            Filters =
            [
                UnitFilter,
                new FilterJson
                {
                    Column = "Dim.Name",
                    Operator = "=",
                    Value = "x",
                },
            ],
        };

        RequiredTables(schema, filteredToOneDim)
            .Should()
            .Equal(RequiredTables(schema, FactsByDim(UnitFilter)));
    }

    [Fact]
    public void SummaryIsStillJoinedWhenTheQueryNamesIt()
    {
        var query = FactsByDim(UnitFilter);
        query.Aggregations.Add(
            new AggregationJson { Column = "Summary.Total", Function = AggregationType.Sum }
        );

        RequiredTables(BridgedSchema(bridgeHasUnit: true), query)
            .Should()
            .Equal("Bridge", "Dim", "Fact", "Summary", "Unit");
    }

    [Fact]
    public void SummaryIsStillTheRouteWhenTheQueryDoesNotNameFact()
    {
        var query = new QueryJson
        {
            Select = ["Dim.Name"],
            Aggregations =
            [
                new AggregationJson { Column = "Unit.Id", Function = AggregationType.Count },
            ],
        };

        RequiredTables(BridgedSchema(bridgeHasUnit: false), query)
            .Should()
            .Equal("Dim", "Summary", "Unit");
    }
}
