using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;

namespace MatBiz.Kernel.Todos;

/// <summary>
/// The source of the kind <c>kernel.todo</c> (K-13's seam): a task in short for links, <c>/Open</c> and the header of a tab, only when the one
/// who acts sees it (<see cref="ITodos.GetAsync"/>). Tasks are personal: the search of the whole app does not list them.
/// </summary>
internal sealed class TodoRecordSource(TodoService todos) : IRecordSource
{
    public string RecordType => TodoService.RecordType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        await todos.GetAsync(id, ct) is { } todo
            ? new RecordSummaryDto(new RecordRef(RecordType, todo.Id), todo.Title, todo.Line ?? todo.Note, todo.Icon)
            : null;

    public Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RecordSummaryDto>>([]);
}
