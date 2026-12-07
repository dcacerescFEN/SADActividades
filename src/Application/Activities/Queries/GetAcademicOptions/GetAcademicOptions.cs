using System.Globalization;
using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetAcademicOptions;

public sealed record GetAcademicOptions(bool Professors, string Search) : IRequest<ApiResponse<IReadOnlyList<AcademicOptionDTO>>>;

public sealed class GetAcademicOptionsHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetAcademicOptions, ApiResponse<IReadOnlyList<AcademicOptionDTO>>>
{
    public async Task<ApiResponse<IReadOnlyList<AcademicOptionDTO>>> Handle(GetAcademicOptions request, CancellationToken ct)
    {
        var search = request.Search;
        if (request.Professors)
        {
            var professors = await db.Professors.AsNoTracking().Where(x => x.Active
                    && (x.Name.Contains(search) || x.SadCode.Contains(search)))
                .OrderBy(x => x.Name).ThenBy(x => x.SadCode).Take(40).ToListAsync(ct);
            return responses.Success<IReadOnlyList<AcademicOptionDTO>>([.. professors.Select(x =>
                new AcademicOptionDTO(x.Id.ToString(CultureInfo.InvariantCulture), x.Name))]);
        }
        var courses = await db.CourseSections.AsNoTracking().Where(x => x.Active
                && (x.Name.Contains(search) || x.CourseCode.Contains(search) || x.Period.Contains(search)))
            .OrderByDescending(x => x.Period).ThenBy(x => x.CourseCode).ThenBy(x => x.SectionCode).Take(40).ToListAsync(ct);
        return responses.Success<IReadOnlyList<AcademicOptionDTO>>([.. courses.Select(x =>
            new AcademicOptionDTO(x.Id.ToString(CultureInfo.InvariantCulture),
                $"{x.Period} · {x.CourseCode}-{x.SectionCode} · {x.Name}", x.Period, x.CourseCode, x.SectionCode))]);
    }
}
