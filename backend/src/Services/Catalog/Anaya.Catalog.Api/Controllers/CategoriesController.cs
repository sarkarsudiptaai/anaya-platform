using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Categories;
using Anaya.Catalog.Application.Queries.Categories;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>Categories. Reads need catalog.read, writes need catalog.write.</summary>
[Route("api/categories")]
public sealed class CategoriesController : ApiControllerBase
{
    private readonly ISender _sender;

    public CategoriesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<CategoryResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListCategoriesQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<CategoryResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCategoryByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<CategoryResponse>> Create([FromBody] CreateCategoryRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateCategoryCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<CategoryResponse>> Update(Guid id, [FromBody] UpdateCategoryRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateCategoryCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteCategoryCommand(id), ct);
        return ToActionResult(result);
    }
}
