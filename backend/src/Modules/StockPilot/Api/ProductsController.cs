using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>The item master. Maintained by Admins and inventory operators, readable by any active account.</summary>
[ApiController]
[Route("api/products")]
public sealed class ProductsController(StockPilotDbContext db) : ControllerBase
{
    /// <summary>
    /// Search by SKU or name (<c>search</c>, case-insensitive, anywhere in the text), optionally within one category.
    /// Ordered by SKU, paged on the server. Deactivated products only with <c>includeInactive=true</c>.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ProductDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<ProductDto>>> List(
        [FromQuery] string? search, [FromQuery] int? categoryId, [FromQuery] bool includeInactive,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
        {
            ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
            return ValidationProblem(ModelState);
        }

        var query = db.Products.AsNoTracking();
        if (!includeInactive)
            query = query.Where(x => x.IsActive);
        if (categoryId is { } category)
            query = query.Where(x => x.CategoryId == category);
        if (!string.IsNullOrWhiteSpace(search))
        {
            // EF Core turns Contains into LIKE '%…%' and escapes %, _ and [ in the term, so they match literally.
            var term = search.Trim();
            query = query.Where(x => x.Sku.Contains(term) || x.Name.Contains(term));
        }

        return await Project(query.OrderBy(x => x.Sku)).ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var product = await Project(db.Products.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return product is null ? NotFound() : WithETag(product);
    }

    [HttpPost]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductDto>> Create(CreateProductDto dto, [FromServices] CreateProduct useCase, CancellationToken cancellationToken)
    {
        var product = await useCase.HandleAsync(
            new CreateProductCommand(dto.Sku, dto.Name, dto.Description, dto.CategoryId, dto.UnitOfMeasureId, dto.ReorderThreshold),
            cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = product.Id }, await ReadAsync(product.Id, cancellationToken));
    }

    /// <summary>Change name, description, category and reorder threshold. Needs If-Match (428 without, 412 when stale).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ProductDto> Update(Guid id, UpdateProductDto dto, [FromServices] UpdateProduct useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, new UpdateProductCommand(dto.Name, dto.Description, dto.CategoryId, dto.ReorderThreshold),
            Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>Hide the product from new use. Never deleted: stock history will refer to it. If-Match optional.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ProductDto> Deactivate(Guid id, [FromServices] ChangeProductActive useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, active: false, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    [HttpPost("{id:guid}/reactivate")]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ProductDto> Reactivate(Guid id, [FromServices] ChangeProductActive useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, active: true, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    private async Task<ProductDto> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        WithETag(await Project(db.Products.AsNoTracking().Where(x => x.Id == id)).SingleAsync(cancellationToken));

    private ProductDto WithETag(ProductDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private IQueryable<ProductDto> Project(IQueryable<Product> query) =>
        from p in query
        join c in db.ProductCategories on p.CategoryId equals c.Id
        join u in db.UnitsOfMeasure on p.UnitOfMeasureId equals u.Id
        select new ProductDto(
            p.Id, p.Sku, p.Name, p.Description, c.Id, c.Name, u.Id, u.Code, p.ReorderThreshold, p.IsActive,
            p.CreatedAtUtc, p.UpdatedAtUtc, p.CreatedBy, p.UpdatedBy, EntityTag.Format(EF.Property<byte[]>(p, RowVersionExtensions.PropertyName)));
}
