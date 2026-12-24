namespace StartIconStudio.Services;

public static class StaRunner
{
    /// <summary>在独立 STA 线程上执行，确保 COM（Shell / IShellLink）可用。</summary>
    public static T Run<T>(Func<T> func)
    {
        T result = default!;
        Exception? error = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        })
        {
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            throw error;
        }

        return result;
    }
}
