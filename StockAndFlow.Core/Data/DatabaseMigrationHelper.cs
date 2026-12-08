using Microsoft.Data.Sqlite;
using Serilog;
using System;
using System.IO;
using System.Threading.Tasks;

namespace StockAndFlow.Data
{
    /// <summary>
    /// Helper class to handle manual database migrations for SQLite.
    /// Used when EnsureCreated() is used instead of EF Core migrations.
    /// </summary>
    public static class DatabaseMigrationHelper
    {
        /// <summary>
        /// Applies schema updates to an existing database.
        /// Safe to run multiple times - checks if columns exist before adding them.
        /// </summary>
        public static async Task ApplySchemaUpdatesAsync(string databasePath)
        {
            if (!File.Exists(databasePath))
            {
                Log.Information("Database doesn't exist yet, no migration needed");
                return;
            }

            var connectionString = $"Data Source={databasePath}";

            using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync();

            try
            {
                Log.Information("Checking database schema for updates...");

                // Add IsDeleted and DeletedDate columns to InventoryItems if they don't exist
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "IsDeleted", "INTEGER NOT NULL DEFAULT 0");
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "DeletedDate", "TEXT NULL");

                // Unit of measure for the measure-by-weight/volume feature ("each" = counted)
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "UnitOfMeasure", "TEXT NOT NULL DEFAULT 'each'");

                // Labor/packaging cost on top of BOM materials cost
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "ExtraCostPerUnit", "TEXT NOT NULL DEFAULT '0'");

                // Supplies-only items are hidden when recording a sale. Existing items default
                // to sellable so nothing disappears from anyone's list on upgrade.
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "IsSellable", "INTEGER NOT NULL DEFAULT 1");

                // Variants: items sharing a VariantGroupId are the sizes/colours of one product.
                // All three are null for the items that existed before, which have no variants.
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "VariantGroupId", "TEXT NULL");
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "ProductName", "TEXT NULL");
                await AddColumnIfNotExistsAsync(connection, "InventoryItems", "VariantName", "TEXT NULL");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryItems_VariantGroupId", "InventoryItems", "VariantGroupId");

                // Create indexes if they don't exist
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryItems_Name", "InventoryItems", "Name");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryItems_Sku", "InventoryItems", "Sku");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryItems_Category", "InventoryItems", "Category");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryItems_ShopifyProductId", "InventoryItems", "ShopifyProductId");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryItems_IsDeleted", "InventoryItems", "IsDeleted");

                await CreateIndexIfNotExistsAsync(connection, "IX_Sales_TransactionId", "Sales", "TransactionId");
                await CreateIndexIfNotExistsAsync(connection, "IX_Sales_SaleDate", "Sales", "SaleDate");
                await CreateIndexIfNotExistsAsync(connection, "IX_Sales_InventoryItemId", "Sales", "InventoryItemId");
                await CreateIndexIfNotExistsAsync(connection, "IX_Sales_ShopifyOrderId", "Sales", "ShopifyOrderId");
                await CreateIndexIfNotExistsAsync(connection, "IX_Sales_InventoryItemId_SaleDate", "Sales", "InventoryItemId, SaleDate");

                await CreateIndexIfNotExistsAsync(connection, "IX_Expenses_ExpenseDate", "Expenses", "ExpenseDate");
                await CreateIndexIfNotExistsAsync(connection, "IX_Expenses_Category", "Expenses", "Category");
                await CreateIndexIfNotExistsAsync(connection, "IX_Expenses_InventoryItemId", "Expenses", "InventoryItemId");
                await CreateIndexIfNotExistsAsync(connection, "IX_Expenses_Category_ExpenseDate", "Expenses", "Category, ExpenseDate");

                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryAdjustments_AdjustmentDate", "InventoryAdjustments", "AdjustmentDate");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryAdjustments_InventoryItemId", "InventoryAdjustments", "InventoryItemId");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryAdjustments_Reason", "InventoryAdjustments", "Reason");
                await CreateIndexIfNotExistsAsync(connection, "IX_InventoryAdjustments_InventoryItemId_AdjustmentDate", "InventoryAdjustments", "InventoryItemId, AdjustmentDate");

                // Create BomComponents table for the Bill of Materials feature
                await CreateTableIfNotExistsAsync(connection, "BomComponents", @"
                    CREATE TABLE BomComponents (
                        Id TEXT NOT NULL PRIMARY KEY,
                        ParentItemId TEXT NOT NULL,
                        ComponentItemId TEXT NOT NULL,
                        QuantityPerUnit TEXT NOT NULL
                    )");
                await CreateIndexIfNotExistsAsync(connection, "IX_BomComponents_ParentItemId", "BomComponents", "ParentItemId");
                await CreateIndexIfNotExistsAsync(connection, "IX_BomComponents_ComponentItemId", "BomComponents", "ComponentItemId");

                // Customer feature: databases from before it lack the Sales.CustomerId link
                // column and the Customers table entirely (EnsureCreated only builds schema
                // for brand-new databases). Without these, every sales query fails after an
                // upgrade with "no such column: s.CustomerId".
                await AddColumnIfNotExistsAsync(connection, "Sales", "CustomerId", "TEXT NULL");

                // Unit the line was sold in, so invoices for weight/volume goods read
                // "2.5 oz" instead of a bare "2.5". Pre-existing sales were counted.
                await AddColumnIfNotExistsAsync(connection, "Sales", "UnitOfMeasure", "TEXT NOT NULL DEFAULT 'each'");

                // True-profit fields: each line's share of the sale's discount, fees and
                // shipping, plus where it was sold and how it was paid. Existing sales had none.
                await AddColumnIfNotExistsAsync(connection, "Sales", "DiscountAmount", "TEXT NOT NULL DEFAULT '0'");
                await AddColumnIfNotExistsAsync(connection, "Sales", "PlatformFee", "TEXT NOT NULL DEFAULT '0'");
                await AddColumnIfNotExistsAsync(connection, "Sales", "ShippingCost", "TEXT NOT NULL DEFAULT '0'");
                await AddColumnIfNotExistsAsync(connection, "Sales", "PaymentMethod", "TEXT NULL");
                await AddColumnIfNotExistsAsync(connection, "Sales", "SalesChannel", "TEXT NULL");

                await CreateTableIfNotExistsAsync(connection, "Customers", @"
                    CREATE TABLE Customers (
                        Id TEXT NOT NULL PRIMARY KEY,
                        Name TEXT NOT NULL,
                        Email TEXT NULL,
                        Phone TEXT NULL,
                        Address TEXT NULL,
                        Notes TEXT NULL,
                        CreatedDate TEXT NOT NULL,
                        LastModifiedDate TEXT NOT NULL,
                        IsDeleted INTEGER NOT NULL DEFAULT 0,
                        DeletedDate TEXT NULL
                    )");
                await CreateIndexIfNotExistsAsync(connection, "IX_Customers_Name", "Customers", "Name");
                await CreateIndexIfNotExistsAsync(connection, "IX_Customers_Email", "Customers", "Email");

                // Sales-tax default + logo: added with the customer/tax feature but never
                // migrated, so upgraded databases threw "no such column: b.DefaultTaxStateCode"
                // on every Business Settings load.
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "DefaultTaxStateCode", "TEXT NULL");
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "LogoPath", "TEXT NULL");

                // Invoice display choices (all default ON to preserve existing invoice output)
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "ShowLogoOnInvoice", "INTEGER NOT NULL DEFAULT 1");
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "ShowPhoneOnInvoice", "INTEGER NOT NULL DEFAULT 1");
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "ShowEmailOnInvoice", "INTEGER NOT NULL DEFAULT 1");
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "ShowWebsiteOnInvoice", "INTEGER NOT NULL DEFAULT 1");
                await AddColumnIfNotExistsAsync(connection, "BusinessSettings", "ShowTaxIdOnInvoice", "INTEGER NOT NULL DEFAULT 1");

                // Mileage log
                await CreateTableIfNotExistsAsync(connection, "MileageTrips", @"
                    CREATE TABLE MileageTrips (
                        Id TEXT NOT NULL PRIMARY KEY,
                        TripDate TEXT NOT NULL,
                        Distance TEXT NOT NULL,
                        DistanceUnit TEXT NOT NULL DEFAULT 'mi',
                        RatePerUnit TEXT NOT NULL DEFAULT '0',
                        Purpose TEXT NULL,
                        Destination TEXT NULL,
                        Notes TEXT NULL,
                        CreatedDate TEXT NOT NULL
                    )");
                await CreateIndexIfNotExistsAsync(connection, "IX_MileageTrips_TripDate", "MileageTrips", "TripDate");

                Log.Information("Database schema updates completed successfully");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error applying database schema updates");
                throw;
            }
        }

        private static async Task CreateTableIfNotExistsAsync(SqliteConnection connection, string tableName, string createSql)
        {
            var checkSql = $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{tableName}'";
            using var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = checkSql;
            var exists = Convert.ToInt32(await checkCommand.ExecuteScalarAsync()) > 0;

            if (!exists)
            {
                using var createCommand = connection.CreateCommand();
                createCommand.CommandText = createSql;
                await createCommand.ExecuteNonQueryAsync();
                Log.Information("Created table {Table}", tableName);
            }
        }

        private static async Task AddColumnIfNotExistsAsync(SqliteConnection connection, string tableName, string columnName, string columnDefinition)
        {
            // A missing table means this database predates it; EnsureCreated/CreateTableIfNotExists
            // owns table creation, so skip rather than let ALTER TABLE throw.
            using (var tableCheck = connection.CreateCommand())
            {
                tableCheck.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{tableName}'";
                if (Convert.ToInt32(await tableCheck.ExecuteScalarAsync()) == 0)
                {
                    Log.Debug("Table {Table} does not exist; skipping column {Column}", tableName, columnName);
                    return;
                }
            }

            var checkSql = $"SELECT COUNT(*) FROM pragma_table_info('{tableName}') WHERE name='{columnName}'";

            using var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = checkSql;
            var exists = Convert.ToInt32(await checkCommand.ExecuteScalarAsync()) > 0;

            if (!exists)
            {
                var alterSql = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnDefinition}";
                using var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = alterSql;
                await alterCommand.ExecuteNonQueryAsync();
                Log.Information("Added column {Column} to table {Table}", columnName, tableName);
            }
            else
            {
                Log.Debug("Column {Column} already exists in table {Table}", columnName, tableName);
            }
        }

        private static async Task CreateIndexIfNotExistsAsync(SqliteConnection connection, string indexName, string tableName, string columns)
        {
            var checkSql = $"SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='{indexName}'";

            using var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = checkSql;
            var exists = Convert.ToInt32(await checkCommand.ExecuteScalarAsync()) > 0;

            if (!exists)
            {
                var createSql = $"CREATE INDEX {indexName} ON {tableName}({columns})";
                using var createCommand = connection.CreateCommand();
                createCommand.CommandText = createSql;
                await createCommand.ExecuteNonQueryAsync();
                Log.Information("Created index {Index} on table {Table}", indexName, tableName);
            }
            else
            {
                Log.Debug("Index {Index} already exists", indexName);
            }
        }
    }
}
