using CommunityToolkit.Mvvm.Input;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Input;

namespace DVBTTelevizor
{
    /// <summary>
    /// A wrapper around AsyncRelayCommand that marshals CanExecuteChanged events to the UI thread.
    /// This prevents "interface marshalled for different thread" errors in MAUI handlers.
    /// </summary>
    public class ThreadSafeAsyncRelayCommand : IAsyncRelayCommand
    {
        private readonly AsyncRelayCommand _innerCommand;
        private EventHandler _canExecuteChanged;

        public event EventHandler CanExecuteChanged
        {
            add => _canExecuteChanged += value;
            remove => _canExecuteChanged -= value;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public ThreadSafeAsyncRelayCommand(Func<Task> execute)
        {
            _innerCommand = new AsyncRelayCommand(execute);
            _innerCommand.CanExecuteChanged += OnInnerCanExecuteChanged;
            _innerCommand.PropertyChanged += OnInnerPropertyChanged;
        }

        private void OnInnerCanExecuteChanged(object sender, EventArgs e)
        {
            if (MainThread.IsMainThread)
            {
                _canExecuteChanged?.Invoke(this, e);
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _canExecuteChanged?.Invoke(this, e);
                });
            }
        }

        private void OnInnerPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (MainThread.IsMainThread)
            {
                PropertyChanged?.Invoke(this, e);
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    PropertyChanged?.Invoke(this, e);
                });
            }
        }

        public bool CanExecute(object parameter) => _innerCommand.CanExecute(parameter);

        public void Execute(object parameter) => _innerCommand.Execute(parameter);

        public async Task ExecuteAsync(object parameter) => await _innerCommand.ExecuteAsync(parameter);

        public void Cancel() => _innerCommand.Cancel();

        public void NotifyCanExecuteChanged() => _innerCommand.NotifyCanExecuteChanged();

        public bool IsRunning => _innerCommand.IsRunning;
        public bool CanBeCanceled => _innerCommand.CanBeCanceled;
        public bool IsCancellationRequested => _innerCommand.IsCancellationRequested;
        public Task ExecutionTask => _innerCommand.ExecutionTask;
    }
}
