namespace ForgeSuite.BuildingBlocks.Pagination;

public static class Paging
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 100;

    public static bool IsValid(int page, int pageSize) =>
        page >= 1 && pageSize >= 1 && pageSize <= MaxPageSize;
}
