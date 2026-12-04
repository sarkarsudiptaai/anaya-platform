using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>SKU unit-conversion repository. The composite (SKU, from UoM, to UoM) is unique.</summary>
public interface ISkuUomConversionRepository : IRepository<SkuUomConversion>
{
}
