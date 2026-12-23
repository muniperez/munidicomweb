using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace MuniDicom.Core.Query;

/// <summary>Builds parameterised, provider-neutral predicates over string columns.</summary>
internal static class Predicates
{
    private static readonly MethodInfo LikeMethod = typeof(DbFunctionsExtensions).GetMethod(
        nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)])!;

    private static readonly MethodInfo CompareMethod = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;

    private static readonly MethodInfo ContainsMethod = typeof(Enumerable).GetMethods()
        .Single(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2)
        .MakeGenericMethod(typeof(string));

    private sealed class Holder<T>(T value)
    {
        public T Value { get; } = value;
    }

    private static Expression Param<T>(T value) =>
        Expression.Property(Expression.Constant(new Holder<T>(value)), nameof(Holder<T>.Value));

    public static Expression<Func<T, bool>> Equal<T>(Expression<Func<T, string?>> column, string value) =>
        Build(column, c => Expression.Equal(c, Param(value)));

    public static Expression<Func<T, bool>> Like<T>(Expression<Func<T, string?>> column, string pattern) =>
        Build(column, c => Expression.Call(LikeMethod, Expression.Constant(EF.Functions), c, Param(pattern), Expression.Constant("\\")));

    public static Expression<Func<T, bool>> In<T>(Expression<Func<T, string?>> column, IReadOnlyCollection<string> values) =>
        Build(column, c => Expression.Call(ContainsMethod, Param(values.ToList()), c));

    public static Expression<Func<T, bool>> Range<T>(Expression<Func<T, string?>> column, string? from, string? to) =>
        Build(column, c =>
        {
            Expression body = Expression.NotEqual(c, Expression.Constant(null, typeof(string)));
            if (from is not null)
            {
                body = Expression.AndAlso(body, Expression.GreaterThanOrEqual(Expression.Call(CompareMethod, c, Param(from)), Expression.Constant(0)));
            }

            if (to is not null)
            {
                body = Expression.AndAlso(body, Expression.LessThanOrEqual(Expression.Call(CompareMethod, c, Param(to)), Expression.Constant(0)));
            }

            return body;
        });

    private static Expression<Func<T, bool>> Build<T>(Expression<Func<T, string?>> column, Func<Expression, Expression> body) =>
        Expression.Lambda<Func<T, bool>>(body(column.Body), column.Parameters);
}
