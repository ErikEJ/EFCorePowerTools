using Microsoft.EntityFrameworkCore.SqlServer.Scaffolding.Internal;
using Xunit;

namespace UnitTests
{
    public class PatchedSqlServerDatabaseModelFactoryTests
    {
        [Fact]
        public void IndexTablesAndViewsCteDoesNotReadTemporalTypeBeforeSqlServer2016()
        {
#pragma warning disable EF1001
            var cte = PatchedSqlServerDatabaseModelFactory.GetIndexTablesAndViewsCte(supportsTemporalTable: false);
#pragma warning restore EF1001

            Assert.DoesNotContain("[is_ms_shipped], [temporal_type]", cte);
            Assert.Contains("[is_ms_shipped], 0 AS [temporal_type]\n    FROM [sys].[tables]", cte.Replace("\r\n", "\n"));
        }

        [Fact]
        public void IndexTablesAndViewsCteReadsTemporalTypeWhenTemporalTablesAreSupported()
        {
#pragma warning disable EF1001
            var cte = PatchedSqlServerDatabaseModelFactory.GetIndexTablesAndViewsCte(supportsTemporalTable: true);
#pragma warning restore EF1001

            Assert.Contains("[is_ms_shipped], [temporal_type]\n    FROM [sys].[tables]", cte.Replace("\r\n", "\n"));
        }
    }
}