using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.UnitTests.Support;

namespace RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.UnitTests.Tests;

/// <summary>
///     Compile tests for the generator: each DTO shape is generated and compiled together with the generated code.
/// </summary>
public class ServiceGeneratorTests
{
    private const string Usings = """
                                  using RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes;

                                  """;

    private static GeneratorResult Generate(string dto)
    {
        return GeneratorHarness.Run(Usings + dto);
    }

    private static string DiagnosticMessage(GeneratorResult result)
    {
        Assert.Empty(result.Exceptions);
        var diagnostic = Assert.Single(result.GeneratorDiagnostics);
        Assert.Equal("DSG001", diagnostic.Id);
        return diagnostic.GetMessage();
    }

    public class WriteMode
    {
        [Fact]
        public void GuidKeyWithTimestamps_GeneratesFullCrud()
        {
            var result = Generate("""
                                  namespace Sample.Models;

                                  [DbTable("Widget")]
                                  public class WidgetDto
                                  {
                                      [DbKey]
                                      public required Guid Id { get; init; }

                                      [CreatedAtProperty]
                                      public required DateTime CreatedAtUtc { get; init; }

                                      [UpdatedAtProperty]
                                      public required DateTime UpdatedAtUtc { get; init; }

                                      public required string Name { get; init; }
                                      public required int Quantity { get; init; }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.Contains("PostAsync(WidgetServicePostRequest request", result.Source);
            Assert.Contains("PutAsync(WidgetServicePutRequest request", result.Source);
            Assert.Contains("PatchAsync(WidgetServicePatchRequest request", result.Source);
            Assert.Contains("genericDtoStorage.DeleteByKeyAsync", result.Source);
            Assert.DoesNotContain("DeletedAtColumn", result.Source);
        }

        [Fact]
        public void CompositeKey_IsReported()
        {
            var message = DiagnosticMessage(Generate("""
                                                     namespace Sample.Models;

                                                     [DbTable("Link")]
                                                     [DoNotGeneratePost]
                                                     public class LinkDto
                                                     {
                                                         [DbKey]
                                                         public required Guid ParentId { get; init; }

                                                         [DbKey]
                                                         public required Guid ChildId { get; init; }

                                                         [CreatedAtProperty]
                                                         public required DateTime CreatedAtUtc { get; init; }

                                                         [UpdatedAtProperty]
                                                         public required DateTime UpdatedAtUtc { get; init; }
                                                     }
                                                     """));

            Assert.Contains("more than one [DbKey]", message);
        }

        [Fact]
        public void MissingTimestamps_IsReported()
        {
            var message = DiagnosticMessage(Generate("""
                                                     namespace Sample.Models;

                                                     [DbTable("Widget")]
                                                     public class WidgetDto
                                                     {
                                                         [DbKey]
                                                         public required Guid Id { get; init; }

                                                         public required string Name { get; init; }
                                                     }
                                                     """));

            Assert.Contains("[CreatedAtProperty] and [UpdatedAtProperty]", message);
        }

        [Fact]
        public void MissingKey_IsReported()
        {
            var message = DiagnosticMessage(Generate("""
                                                     namespace Sample.Models;

                                                     [DbTable("Widget")]
                                                     [ReadOnlyTable]
                                                     public class WidgetDto
                                                     {
                                                         public required string Name { get; init; }
                                                     }
                                                     """));

            Assert.Contains("no [DbKey]", message);
        }
    }

    public class SoftDelete
    {
        private const string Dto = """
                                   namespace Sample.Models;

                                   [DbTable("Widget")]
                                   [SoftDelete]
                                   public class WidgetDto
                                   {
                                       [DbKey]
                                       public required Guid Id { get; init; }

                                       [CreatedAtProperty]
                                       public required DateTime CreatedAtUtc { get; init; }

                                       [UpdatedAtProperty]
                                       public required DateTime UpdatedAtUtc { get; init; }

                                       public required string Name { get; init; }
                                   }
                                   """;

        [Fact]
        public void Compiles()
        {
            Generate(Dto).AssertCompiles();
        }

        [Fact]
        public void DeleteTakesWhoDeletedTheRowAndMarksIt()
        {
            var source = Generate(Dto).Source;

            Assert.Contains("DeleteAsync(System.Guid id, string deletedBy, System.Threading.CancellationToken", source);
            Assert.Contains("repository.DeleteAsync(id, deletedBy, cancellationToken)", source);
            Assert.Contains("SoftDeleteAttribute.DeletedAtColumn)} = @deletedAtUtc", source);
            Assert.Contains("SoftDeleteAttribute.DeletedByColumn)} = @deletedBy", source);
            Assert.DoesNotContain("DeleteByKeyAsync", source);
        }

        [Fact]
        public void SearchAndLookupLeaveDeletedRowsOut()
        {
            var source = Generate(Dto).Source;

            // The search filter, and the lookup by key.
            Assert.Contains("builder = builder.Where($\"{RedShirt.Example.Api.DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes.SoftDeleteAttribute.DeletedAtColumn)} IS NULL\");",
                source);
            Assert.Contains("= @id AND {RedShirt.Example.Api.DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes.SoftDeleteAttribute.DeletedAtColumn)} IS NULL",
                source);
            Assert.DoesNotContain("genericDtoStorage.GetByKeyAsync", source);
        }

        [Fact]
        public void DeletedColumnsAreNotEntityProperties()
        {
            var source = Generate(Dto).Source;

            Assert.DoesNotContain("DeletedAtUtc {", source);
            Assert.DoesNotContain("DeletedBy {", source);
        }

        [Fact]
        public void NonGuidKey_IsReported()
        {
            var message = DiagnosticMessage(Generate("""
                                                     namespace Sample.Models;

                                                     [DbTable("Widget")]
                                                     [SoftDelete]
                                                     [DoNotGeneratePost]
                                                     public class WidgetDto
                                                     {
                                                         [DbKey]
                                                         public required int Id { get; init; }

                                                         [CreatedAtProperty]
                                                         public required DateTime CreatedAtUtc { get; init; }

                                                         [UpdatedAtProperty]
                                                         public required DateTime UpdatedAtUtc { get; init; }
                                                     }
                                                     """));

            Assert.Contains("[SoftDelete]", message);
        }
    }

    public class ReadOnlyTable
    {
        [Fact]
        public void StringKeyWithoutTimestamps_GeneratesOnlyReads()
        {
            var result = Generate("""
                                  namespace Sample.Models;

                                  [DbTable("Country")]
                                  [ReadOnlyTable]
                                  public class CountryDto
                                  {
                                      [DbKey]
                                      public required string Code { get; init; }

                                      public required string Name { get; init; }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.Contains("GetByIdAsync(string id, System.Threading.CancellationToken", result.Source);
            Assert.Contains("SearchAsync(CountryServiceSearchRequest parameters", result.Source);
            Assert.DoesNotContain("PostAsync", result.Source);
            Assert.DoesNotContain("PutAsync", result.Source);
            Assert.DoesNotContain("PatchAsync", result.Source);
            Assert.DoesNotContain("DeleteAsync", result.Source);
            Assert.DoesNotContain("UpsertAsync", result.Source);
            // Without UpdatedAt, search orders by the key, ascending, and continues after the last key.
            Assert.Contains("nameof(Sample.Models.Generated.CountryEntity.Code))} ASC", result.Source);
            Assert.Contains(") > (@last0)", result.Source);
            Assert.Contains("public required string LastCode { get; init; }", result.Source);
        }

        [Fact]
        public void IntegerKeyWithTimestamps_OrdersByUpdatedAt()
        {
            var result = Generate("""
                                  namespace Sample.Models;

                                  [DbTable("Rate")]
                                  [ReadOnlyTable]
                                  public class RateDto
                                  {
                                      [DbKey]
                                      public required long Id { get; init; }

                                      [CreatedAtProperty]
                                      public required DateTime CreatedAtUtc { get; init; }

                                      [UpdatedAtProperty]
                                      public required DateTime UpdatedAtUtc { get; init; }

                                      public required int Value { get; init; }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.Contains("GetByIdAsync(long id, System.Threading.CancellationToken", result.Source);
            Assert.Contains("nameof(Sample.Models.Generated.RateEntity.UpdatedAtUtc))} DESC", result.Source);
            Assert.Contains("public required long LastId { get; init; }", result.Source);
            Assert.DoesNotContain("PostAsync", result.Source);
        }

        [Fact]
        public void EnumKey_Compiles()
        {
            var result = Generate("""
                                  namespace Sample.Models.Enums
                                  {
                                      public enum Region
                                      {
                                          North,
                                          South
                                      }
                                  }

                                  namespace Sample.Models
                                  {
                                      [DbTable("RegionInfo")]
                                      [ReadOnlyTable]
                                      public class RegionInfoDto
                                      {
                                          [DbKey]
                                          public required Sample.Models.Enums.Region Region { get; init; }

                                          public required string Label { get; init; }
                                      }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.Contains("GetByIdAsync(Sample.Models.Enums.Region id", result.Source);
        }

        [Fact]
        public void CompositeKey_SearchesByEveryKeyWithoutLookup()
        {
            var result = Generate("""
                                  namespace Sample.Models;

                                  [DbTable("OrderLine")]
                                  [ReadOnlyTable]
                                  public class OrderLineDto
                                  {
                                      [DbKey]
                                      public required Guid OrderId { get; init; }

                                      [DbKey]
                                      public required int LineNumber { get; init; }

                                      public required string Sku { get; init; }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.DoesNotContain("GetByIdAsync", result.Source);
            Assert.DoesNotContain("IGenericMySqlDtoStorage", result.Source);
            Assert.DoesNotContain("AddGenericMysqlDtoHandler", result.Source);
            Assert.Contains("private const string TableName = \"OrderLine\";", result.Source);
            // Every key is a filter.
            Assert.Contains("public required System.Guid? OrderId { get; init; }", result.Source);
            Assert.Contains("public required int? LineNumber { get; init; }", result.Source);
            // Keys in declaration order, ascending, continued by row value.
            var orderBy = result.Source.IndexOf("OrderLineEntity.OrderId))} ASC", StringComparison.Ordinal);
            var thenBy = result.Source.IndexOf("OrderLineEntity.LineNumber))} ASC", StringComparison.Ordinal);
            Assert.True(orderBy >= 0 && thenBy > orderBy);
            Assert.Contains(") > (@last0, @last1)", result.Source);
        }

        [Fact]
        public void CompositeKeyWithUpdatedAt_IsReported()
        {
            var message = DiagnosticMessage(Generate("""
                                                     namespace Sample.Models;

                                                     [DbTable("OrderLine")]
                                                     [ReadOnlyTable]
                                                     public class OrderLineDto
                                                     {
                                                         [DbKey]
                                                         public required Guid OrderId { get; init; }

                                                         [DbKey]
                                                         public required int LineNumber { get; init; }

                                                         [UpdatedAtProperty]
                                                         public required DateTime UpdatedAtUtc { get; init; }
                                                     }
                                                     """));

            Assert.Contains("composite key and [UpdatedAtProperty]", message);
        }

        [Fact]
        public void SoftDelete_LeavesDeletedRowsOutOfReads()
        {
            var result = Generate("""
                                  namespace Sample.Models;

                                  [DbTable("Country")]
                                  [ReadOnlyTable]
                                  [SoftDelete]
                                  public class CountryDto
                                  {
                                      [DbKey]
                                      public required string Code { get; init; }

                                      public required string Name { get; init; }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.Contains("GetByIdAsync(string id", result.Source);
            Assert.Contains("= @id AND {", result.Source);
            Assert.Contains("DeletedAtColumn)} IS NULL\");", result.Source);
            Assert.DoesNotContain("DeleteAsync", result.Source);
        }

        [Fact]
        public void DoNotGenerateService_KeepsRepositoryOnly()
        {
            var result = Generate("""
                                  namespace Sample.Models;

                                  [DbTable("Country")]
                                  [ReadOnlyTable]
                                  [DoNotGenerateService]
                                  public class CountryDto
                                  {
                                      [DbKey]
                                      public required string Code { get; init; }
                                  }
                                  """);

            result.AssertCompiles();
            Assert.Contains("internal interface ICountryRepository", result.Source);
            Assert.DoesNotContain("internal partial class CountryService", result.Source);
        }
    }
}
