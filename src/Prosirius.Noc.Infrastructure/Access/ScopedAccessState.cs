using Prosirius.Noc.Application.Access;

namespace Prosirius.Noc.Infrastructure.Access;

/// <summary>
/// Holds the access context for one DI scope (an HTTP request or a background job). Starts anonymous with no
/// customers. A system scope is only entered explicitly by background jobs and is reverted on dispose.
/// </summary>
public sealed class ScopedAccessState : ICurrentAccess, ICustomerScopeAccessor
{
    private AccessContext _context = AccessContext.Anonymous;
    private CustomerScope? _systemScope;

    public AccessContext Current => _context;

    CustomerScope ICustomerScopeAccessor.Current => _systemScope ?? _context.Scope;

    public void Set(AccessContext context) => _context = context;

    public IDisposable BeginSystemScope(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A reason is required for a system scope.", nameof(reason));
        }

        var previous = _systemScope;
        _systemScope = CustomerScope.AllCustomers("system: " + reason);
        return new Revert(() => _systemScope = previous);
    }

    private sealed class Revert(Action action) : IDisposable
    {
        private Action? _action = action;

        public void Dispose()
        {
            _action?.Invoke();
            _action = null;
        }
    }
}
