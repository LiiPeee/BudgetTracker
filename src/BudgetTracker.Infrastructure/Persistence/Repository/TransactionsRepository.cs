using Dapper;
using BudgetTracker.Core.Domain.Dtos.Output;
using BudgetTracker.Core.Domain.Entities;
using BudgetTracker.Core.Domain.Enum;
using BudgetTracker.Core.Domain.Repository;
using System.Data;

namespace BudgetTracker.Infrastructure.Persistence.Repository;

public class TransactionsRepository : AccountScopedRepositoryBase<Transactions>, ITransactionsRepository
{
    public TransactionsRepository(DbSession connection) : base(connection)
    {
    }

    // Colunas explícitas para o multi-mapping (splitOn "Id,Id"): a ordem é fixa,
    // independente da ordem física das colunas no Postgres. Com `SELECT *` qualquer
    // alteração de schema poderia quebrar o mapeamento silenciosamente.
    private const string TransactionWithContactAndCategoryColumns = @"
        t.Id, t.AccountId, t.Amount, t.Name, t.Description, t.Paid,
        t.NumberOfInstallment, t.DateOfInstallment, t.CompetenceDate,
        t.QuantityInstallment, t.RecurrenceId, t.ContactId, t.SubCategoryId,
        t.CategoryId, t.TypeTransactionId, t.CreatedAt, t.UpdatedAt,
        ct.Id, ct.AccountId, ct.Name, ct.Email, ct.Phone, ct.Document,
        ct.IsActive, ct.TypeContactId, ct.CreatedAt, ct.UpdatedAt,
        cat.Id, cat.Name, cat.Description, cat.IsActive, cat.CreatedAt, cat.UpdatedAt,
        sub.Id, sub.Name, sub.Description, sub.IsActive, sub.CategoryId, sub.AccountId, sub.CreatedAt, sub.UpdatedAt";

    private const string TransactionWithContactColumns = @"
        t.Id, t.AccountId, t.Amount, t.Name, t.Description, t.Paid,
        t.NumberOfInstallment, t.DateOfInstallment, t.CompetenceDate,
        t.QuantityInstallment, t.RecurrenceId, t.ContactId, t.SubCategoryId,
        t.CategoryId, t.TypeTransactionId, t.CreatedAt, t.UpdatedAt,
        ct.Id, ct.AccountId, ct.Name, ct.Email, ct.Phone, ct.Document,
        ct.IsActive, ct.TypeContactId, ct.CreatedAt, ct.UpdatedAt";

    // FILTRO POR CATEGORIA, TIPO, MES E ANO
    public async Task<IPagedResult<Transactions>> FilterTransactionsByCategoryAsync(long accountId, string categoryName, string type, long month, long year, int pageNumber = 1)
    {
        const int pageSize = 10;

        pageNumber = Math.Max(1, pageNumber);
        var offset = (pageNumber - 1) * pageSize;

        var query = $@"
SELECT {TransactionWithContactAndCategoryColumns}
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        WHERE t.AccountId = @AccountId AND tp.Name = @Type AND {CategorySql.Normalize("cat.Name")} = {CategorySql.Normalize("@Category")} 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
        ORDER BY t.Id DESC
        LIMIT @PageSize OFFSET @OffSet;

        SELECT COUNT(1)
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        WHERE t.AccountId = @AccountId AND tp.Name = @Type AND {CategorySql.Normalize("cat.Name")} = {CategorySql.Normalize("@Category")} 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year);";

        await _db.OpenAsync();

        using var multi = await _db._connection.QueryMultipleAsync(
            query,
            new { AccountId = accountId, Month = month, Year = year, OffSet = offset, PageSize = pageSize, Type = type, Category = categoryName },
            _db._transaction);

        var items = multi.Read<Transactions, Contact, Category, SubCategory,Transactions>(
            (t, c, cat, sub) =>
            {
                t.Contact = c;
                t.Category = cat;
                t.SubCategory = sub;
                return t;
            },
            splitOn: "Id,Id").ToList();

        var totalRecords = (int)await multi.ReadSingleAsync<long>();

        return new IPagedResult<Transactions>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalRecords = totalRecords,
            Items = items
        };
    }

    public async Task<IPagedResult<Transactions>> FilterTransactionsByTypeAsync(long accountId, string type, long month, long year, int pageNumber = 1)
    {
        const int pageSize = 10;

        pageNumber = Math.Max(1, pageNumber);
        var offset = (pageNumber - 1) * pageSize;

        var query = $@"
SELECT {TransactionWithContactAndCategoryColumns}
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        WHERE t.AccountId = @AccountId AND tp.Name = @Type 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
        ORDER BY t.Id DESC
        LIMIT @PageSize OFFSET @OffSet;

        SELECT COUNT(1)
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        WHERE t.AccountId = @AccountId AND tp.Name = @Type 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year);";

        await _db.OpenAsync();

        using var multi = await _db._connection.QueryMultipleAsync(
            query,
            new { AccountId = accountId, Month = month, Year = year, OffSet = offset, PageSize = pageSize, Type = type },
            _db._transaction);

        var items = multi.Read<Transactions, Contact, Category,SubCategory,  Transactions>(
            (t, c, cat, sub) =>
            {
                t.Contact = c;
                t.Category = cat;
                t.SubCategory = sub;
                return t;
            },
            splitOn: "Id,Id").ToList();

        var totalRecords = (int)await multi.ReadSingleAsync<long>();

        return new IPagedResult<Transactions>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalRecords = totalRecords,
            Items = items
        };
    }

    public async Task<IPagedResult<Transactions>> FilterByMonthAndYearAsync(long accountId, long month, long year, int pageNumber = 1)
    {
        const int pageSize = 10;

        pageNumber = Math.Max(1, pageNumber);
        var offset = (pageNumber - 1) * pageSize;

        var query = $@"
SELECT {TransactionWithContactAndCategoryColumns}
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        WHERE t.AccountId = @AccountId 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
        ORDER BY t.Id DESC
        LIMIT @PageSize OFFSET @OffSet;

        SELECT COUNT(1)
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        WHERE t.AccountId = @AccountId 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year);";

        await _db.OpenAsync();

        using var multi = await _db._connection.QueryMultipleAsync(
            query,
            new { AccountId = accountId, Month = month, Year = year, OffSet = offset, PageSize = pageSize },
            _db._transaction);

        var items = multi.Read<Transactions, Contact, Category,SubCategory,Transactions>(
            (t, c, cat,sub) =>
            {
                t.Contact = c;
                t.Category = cat;
                t.SubCategory = sub;
                return t;
            },
            splitOn: "Id,Id").ToList();

        var totalRecords = (int)await multi.ReadSingleAsync<long>();

        return new IPagedResult<Transactions>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalRecords = totalRecords,
            Items = items
        };
    }

    // Parcelas são as linhas com "1/3", "2/3"...: a recorrência escolhida não importa.
    public async Task<IPagedResult<Transactions>> FilterAllInstallmentsAsync(long accountId, long month, long year, string type, int pageNumber = 1)
    {
        const int pageSize = 10;

        pageNumber = Math.Max(1, pageNumber);
        var offset = (pageNumber - 1) * pageSize;

        var query = $@"
SELECT {TransactionWithContactAndCategoryColumns}
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        WHERE t.AccountId = @AccountId
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month
            AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
            AND t.QuantityInstallment IS NOT NULL
            AND tp.Name = @Type
        ORDER BY t.Id DESC
        LIMIT @PageSize OFFSET @OffSet;

        SELECT COUNT(1)
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        WHERE t.AccountId = @AccountId
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
            AND t.QuantityInstallment IS NOT NULL
            AND tp.Name = @Type;";

        await _db.OpenAsync();

        using var multi = await _db._connection.QueryMultipleAsync(
            query,
            new { AccountId = accountId, Month = month, Type = type, Year = year, OffSet = offset, PageSize = pageSize },
            _db._transaction);

        var items = multi.Read<Transactions, Contact, Category, SubCategory,Transactions>(
            (t, c, cat, sub) =>
            {
                t.Contact = c;
                t.Category = cat;
                t.SubCategory = sub;
                return t;
            },
            splitOn: "Id,Id").ToList();

        var totalRecords = (int)await multi.ReadSingleAsync<long>();

        return new IPagedResult<Transactions>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalRecords = totalRecords,
            Items = items
        };
    }


    public async Task<IPagedResult<Transactions>> FilterByContactAsync(long accountId, long year, long month, string type, long contactId, int pageNumber = 1)
    {

        const int pageSize = 10;

        pageNumber = Math.Max(1, pageNumber);
        var offset = (pageNumber - 1) * pageSize;

        var query = $@"
SELECT {TransactionWithContactAndCategoryColumns}
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        WHERE t.AccountId = @AccountId AND tp.Name = @Type 
            AND ct.Id = @ContactId
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
        ORDER BY t.Id DESC
        LIMIT @PageSize OFFSET @OffSet;

        SELECT COUNT(1)
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        INNER JOIN TypeTransaction tp ON t.TypeTransactionId = tp.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        WHERE t.AccountId = @AccountId AND tp.Name = @Type 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year) AND ct.Id = @ContactId ;";

        await _db.OpenAsync();

        using var multi = await _db._connection.QueryMultipleAsync(
            query,
            new { AccountId = accountId, Month = month, Year = year, OffSet = offset, PageSize = pageSize, ContactId = contactId, Type = type },
            _db._transaction);

        var items = multi.Read<Transactions, Contact, Category, SubCategory, Transactions>(
            (t, c, cat, sub) =>
            {
                t.Contact = c;
                t.Category = cat;
                t.SubCategory = sub;
                return t;
            },
            splitOn: "Id,Id").ToList();

        var totalRecords = (int)await multi.ReadSingleAsync<long>();

        return new IPagedResult<Transactions>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalRecords = totalRecords,
            Items = items
        };
    }

    public async Task<decimal> FilterExpenseMonthAndYearAsync(long accountId, long year, long month)
    {
        const string query = @"
        SELECT COALESCE(SUM(t.Amount), 0)
        FROM Transactions t
        WHERE t.AccountId = @AccountId
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
            AND t.TypeTransactionId = @TypeId";

        await _db.OpenAsync();

        return await _db._connection.ExecuteScalarAsync<decimal>(query, new { AccountId = accountId, Month = month, Year = year, TypeId = (long)TypeTransactions.EXPENSE }, _db._transaction);
    }

    public async Task<decimal> FilterIncomeMonthAndYearAsync(long accountId, long year, long month)
    {
        const string query = @"
        SELECT COALESCE(SUM(t.Amount), 0)
        FROM Transactions t
        WHERE t.AccountId = @AccountId
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)
            AND t.TypeTransactionId = @TypeId";

        await _db.OpenAsync();

        return await _db._connection.ExecuteScalarAsync<decimal>(query, new { AccountId = accountId, Month = month, Year = year, TypeId = (long)TypeTransactions.INCOME }, _db._transaction);
    }

    public async Task<List<Transactions>> FilterExpenseMonthWithContactAsync(long accountId, long year, long month)
    {
        var query = $@"SELECT {TransactionWithContactColumns}
        FROM Transactions t 
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        WHERE t.AccountId = @AccountId 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)";

        await _db.OpenAsync();

        var result = await _db._connection.QueryAsync<Transactions, Contact, Transactions>(query, (t, c) =>
        {
            t.Contact = c;
            return t;
        },
        new { AccountId = accountId, Month = month, Year = year }, transaction: _db._transaction, splitOn: "Id");

        return result.ToList();
    }

    public async Task<bool> MarkAsPaidAsync(long id, long accountId, bool paid)
    {
        const string query = @"UPDATE Transactions SET Paid = @Paid WHERE Id = @Id AND AccountId = @AccountId";

        await _db.OpenAsync();

        var rows = await _db._connection.ExecuteAsync(query, new { Id = id, AccountId = accountId, Paid = paid }, _db._transaction);
        return rows > 0;
    }

    public async Task<decimal> GetExpenseTotalByCategoryAsync(long accountId, long categoryId, int month, int year)
    {
        const string query = @"
        SELECT COALESCE(SUM(t.Amount), 0)
        FROM Transactions t
        WHERE t.AccountId = @AccountId
            AND t.CategoryId = @CategoryId
            AND t.TypeTransactionId = @ExpenseType
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year)";

        await _db.OpenAsync();

        return await _db._connection.ExecuteScalarAsync<decimal>(query, new
        {
            AccountId = accountId,
            CategoryId = categoryId,
            Month = month,
            Year = year,
            ExpenseType = (long)TypeTransactions.EXPENSE
        }, _db._transaction);
    }

    public async Task<IPagedResult<Transactions>> FilterByPaidAsync(long accountId, long month, long year, bool paid, int pageNumber = 1)
    {

        const int pageSize = 10;

        pageNumber = Math.Max(1, pageNumber);
        var offset = (pageNumber - 1) * pageSize;

        var query = $@"
SELECT {TransactionWithContactAndCategoryColumns}
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        WHERE t.AccountId = @AccountId 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year) AND t.Paid = @Paid
        ORDER BY t.Id DESC
        LIMIT @PageSize OFFSET @OffSet;

        SELECT COUNT(1)
        FROM Transactions t
        LEFT JOIN Contact ct ON t.ContactId = ct.Id
        LEFT JOIN SubCategory sub ON t.SubCategoryId = sub.Id
        LEFT JOIN Category cat ON t.CategoryId = cat.Id
        WHERE t.AccountId = @AccountId 
            AND (EXTRACT(MONTH FROM t.CompetenceDate) = @Month AND EXTRACT(YEAR FROM t.CompetenceDate) = @Year) AND t.Paid = @Paid;";

        await _db.OpenAsync();

        using var multi = await _db._connection.QueryMultipleAsync(
            query,
            new { AccountId = accountId, Month = month, Year = year, Paid = paid, OffSet = offset, PageSize = pageSize },
            _db._transaction);

        var items = multi.Read<Transactions, Contact, Category,SubCategory, Transactions>(
            (t, c, cat,sub) =>
            {
                t.Contact = c;
                t.Category = cat;
                t.SubCategory = sub;
                return t;
            },
            splitOn: "Id,Id").ToList();

        var totalRecords = (int)await multi.ReadSingleAsync<long>();

        return new IPagedResult<Transactions>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalRecords = totalRecords,
            Items = items
        };
    }
}


