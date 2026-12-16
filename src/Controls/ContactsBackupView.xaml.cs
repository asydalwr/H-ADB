using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using H_ADB.Models;
using H_ADB.Services;
using Microsoft.Win32;

namespace H_ADB.Controls;

public partial class ContactsBackupView : UserControl
{
    private readonly AdbService _adb;
    private readonly List<ContactInfo> _all = new();
    private readonly ObservableCollection<ContactInfo> _filtered = new();
    private bool _isBusy;

    public ContactsBackupView(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();
        ContactsGrid.ItemsSource = _filtered;
    }

    private async void LoadContacts_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial))
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_isBusy) return;
        SetBusy(true);

        try
        {
            var (list, err) = await _adb.QueryContactsAsync();
            _all.Clear();
            _all.AddRange(list);
            ApplyFilterAndBind();

            if (!string.IsNullOrEmpty(err))
            {
                _adb.LogMessage($"[WARN] {err}");
                MessageBox.Show(err, "Contacts Access Restricted", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally { SetBusy(false); }
    }

    private void ApplyFilterAndBind()
    {
        string q = TxtSearch.Text.Trim();
        _filtered.Clear();
        foreach (var c in _all)
        {
            if (string.IsNullOrEmpty(q) ||
                c.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.PhonesDisplay.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.EmailsDisplay.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _filtered.Add(c);
            }
        }
        UpdateCount();
    }

    private void UpdateCount()
    {
        int sel = _all.Count(c => c.IsSelected);
        LblCount.Text = $"Contacts Loaded: {_all.Count}  |  Selected: {sel}";
    }

    private async void ExportVcf_Click(object sender, RoutedEventArgs e)
    {
        var selected = _all.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("No contacts selected to export. Click 'Load Device Contacts' first.", "Export Contacts", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Export Contacts as vCard 3.0",
            Filter = "vCard File (*.vcf)|*.vcf",
            FileName = $"Contacts_Backup_{DateTime.Now:yyyyMMdd_HHmm}.vcf"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            await _adb.ExportContactsToVcfAsync(selected, dlg.FileName);
            MessageBox.Show($"Exported {selected.Count} contact(s) to:\n{dlg.FileName}", "Export Successful", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _adb.LogMessage($"[ERROR] Failed to write .vcf file: {ex.Message}");
            MessageBox.Show($"Failed to export contacts:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BrowseVcf_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select vCard (.vcf) File to Import",
            Filter = "vCard Files (*.vcf)|*.vcf|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        TxtImportPath.Text = dlg.FileName;
        try
        {
            string content = File.ReadAllText(dlg.FileName);
            int count = Regex.Matches(content, "BEGIN:VCARD", RegexOptions.IgnoreCase).Count;
            LblImportHint.Text = $"Selected: {Path.GetFileName(dlg.FileName)} ({count} vCard contact entry/entries detected).";
        }
        catch { }
    }

    private async void ImportVcf_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial))
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string path = TxtImportPath.Text.Trim();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            MessageBox.Show("Please select a valid local .vcf file.", "Import Contacts", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SetBusy(true);
        try
        {
            var res = await _adb.ImportVcfToDeviceAsync(path);
            if (res.Success)
            {
                MessageBox.Show("vCard file pushed to /sdcard/Download/hadb_import.vcf and Android's import intent was sent.\nCheck your phone screen to confirm importing the contacts.",
                    "Import Triggered", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        finally { SetBusy(false); }
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        LblSearchPlaceholder.Visibility = string.IsNullOrEmpty(TxtSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilterAndBind();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnLoad.IsEnabled = !busy;
        BtnExport.IsEnabled = !busy;
        BtnImport.IsEnabled = !busy;
    }
}
