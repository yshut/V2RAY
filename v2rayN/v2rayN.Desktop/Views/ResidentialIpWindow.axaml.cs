using v2rayN.Desktop.Base;

namespace v2rayN.Desktop.Views;

public partial class ResidentialIpWindow : WindowBase<ResidentialIpViewModel>
{
    public ResidentialIpWindow()
    {
        InitializeComponent();

        Loaded += Window_Loaded;
        btnCancel.Click += (s, e) => Close();
        ViewModel = new ResidentialIpViewModel(UpdateViewHandler);

        this.WhenActivated(disposables =>
        {
            cmbResidentialProtocol.ItemsSource = ViewModel.ResidentialProtocols;

            this.Bind(ViewModel, vm => vm.SelectedVpnProfile, v => v.cmbVpnProfile.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ChainRemarks, v => v.txtChainRemarks.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ResidentialRemarks, v => v.txtResidentialRemarks.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ResidentialProxy, v => v.txtResidentialProxy.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ResidentialProtocol, v => v.cmbResidentialProtocol.SelectedValue).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Address, v => v.txtAddress.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Port, v => v.txtPort.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Username, v => v.txtUsername.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Password, v => v.txtPassword.Text).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.SaveCmd, v => v.btnSave).DisposeWith(disposables);
        });
    }

    private async Task<bool> UpdateViewHandler(EViewAction action, object? obj)
    {
        if (action == EViewAction.CloseWindow)
        {
            Close(true);
        }

        return await Task.FromResult(true);
    }

    private void Window_Loaded(object? sender, RoutedEventArgs e)
    {
        cmbVpnProfile.Focus();
    }
}
