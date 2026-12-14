using System.Windows;
using NikPod.ViewModels;

namespace NikPod;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
