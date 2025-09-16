using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.QueryParsers.Classic;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Runtime.Versioning;
using OutlookApp = Microsoft.Office.Interop.Outlook.Application;
using OutlookMailItem = Microsoft.Office.Interop.Outlook.MailItem;

// 별칭을 사용하여 모호성을 해결
using LuceneDirectory = Lucene.Net.Store.Directory;

namespace EmailSearcher
{
    [SupportedOSPlatform("windows")]
    public partial class MainForm : Form
    {
        private const LuceneVersion AppLuceneVersion = LuceneVersion.LUCENE_48;
        private string indexPath = Path.Combine(Environment.CurrentDirectory, "LuceneIndex");
        private string configFilePath;
        private string currentFolderPath = string.Empty;
        private Dictionary<string, string> emailCache = new Dictionary<string, string>();
        private ContextMenuStrip? contextMenuStrip;
        private List<string> selectedFolders = new List<string>();

        public MainForm()
        {
            InitializeComponent();
            btnSearch.Enabled = false;
            InitializeContextMenu();
            txtSearch.KeyDown += TxtSearch_KeyDown;
            configFilePath = Path.Combine(indexPath, "config.txt");
            this.Load += MainForm_Load;
            folderTreeView.AfterCheck += folderTreeView_AfterCheck;
        }

        private void MainForm_Load(object? sender, EventArgs e)
        {
            InitializeIndex();
        }

        private void InitializeIndex()
        {
            if (System.IO.Directory.Exists(indexPath))
            {
                if (File.Exists(configFilePath))
                {
                    currentFolderPath = File.ReadAllText(configFilePath);

                    if (System.IO.Directory.Exists(currentFolderPath))
                    {
                        lblStatus.Text = $"Loaded existing index: {currentFolderPath}";
                        btnSearch.Enabled = true;
                        LoadFolderStructure(currentFolderPath);

                        if (HasFolderChanged(currentFolderPath))
                        {
                            lblStatus.Text = "Folder changes detected. Updating index...";
                            IndexEmails(currentFolderPath);
                        }
                        else
                        {
                            lblStatus.Text = "No changes detected. Ready to search.";
                        }
                    }
                    else
                    {
                        lblStatus.Text = "The previously selected folder cannot be found.";
                        PromptFolderSelection();
                    }
                }
                else
                {
                    lblStatus.Text = "The index configuration file is missing.";
                    PromptFolderSelection();
                }
            }
            else
            {
                lblStatus.Text = "Creating the index folder...";
                System.IO.Directory.CreateDirectory(indexPath);
                PromptFolderSelection();
            }
        }

        private void LoadFolderStructure(string rootPath)
        {
            folderTreeView.Nodes.Clear();
            var rootNode = CreateDirectoryNode(new DirectoryInfo(rootPath));
            folderTreeView.Nodes.Add(rootNode);
        }

        private TreeNode CreateDirectoryNode(DirectoryInfo directoryInfo)
        {
            var directoryNode = new TreeNode(directoryInfo.Name)
            {
                Tag = directoryInfo.FullName
            };

            foreach (var dir in directoryInfo.GetDirectories())
            {
                directoryNode.Nodes.Add(CreateDirectoryNode(dir));
            }

            return directoryNode;
        }

        // folderTreeView_AfterCheck 이벤트 핸들러 수정
        private void folderTreeView_AfterCheck(object? sender, TreeViewEventArgs e)
        {
            if (e.Action != TreeViewAction.Unknown && e.Node != null)
            {
                CheckAllChildNodes(e.Node, e.Node.Checked);
                UpdateParentNodes(e.Node);
                selectedFolders = GetSelectedFolders();
            }
        }

        // CheckAllChildNodes 메서드 수정
        private void CheckAllChildNodes(TreeNode? node, bool isChecked)
        {
            if (node == null) return;

            foreach (TreeNode child in node.Nodes)
            {
                if (child != null)
                {
                    child.Checked = isChecked;
                    CheckAllChildNodes(child, isChecked);
                }
            }
        }

        // UpdateParentNodes 메서드 수정
        private void UpdateParentNodes(TreeNode node)
        {
            var parent = node.Parent;
            if (parent != null)
            {
                bool allChecked = true;
                // anyChecked 변수는 실제로 사용되지 않으므로 제거했습니다

                foreach (TreeNode sibling in parent.Nodes)
                {
                    if (!sibling.Checked)
                    {
                        allChecked = false;
                        break;
                    }
                }

                parent.Checked = allChecked;
                UpdateParentNodes(parent);
            }
        }

        // GetCheckedNodes 메서드 수정
        private List<string> GetSelectedFolders()
        {
            List<string> selectedPaths = new List<string>();
            GetCheckedNodes(folderTreeView.Nodes, selectedPaths);
            return selectedPaths;
        }

        private void GetCheckedNodes(TreeNodeCollection nodes, List<string> selectedPaths)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Checked && node.Tag != null)
                {
                    string? path = node.Tag.ToString();
                    if (!string.IsNullOrEmpty(path))
                    {
                        selectedPaths.Add(path);
                    }
                }
                if (node.Nodes.Count > 0)
                {
                    GetCheckedNodes(node.Nodes, selectedPaths);
                }
            }
        }

        private bool HasFolderChanged(string folderPath)
        {
            try
            {
                var lastWriteTimes = System.IO.Directory.GetFiles(folderPath, "*.msg", SearchOption.AllDirectories)
                    .Select(file => File.GetLastWriteTime(file))
                    .OrderByDescending(time => time);

                return lastWriteTimes.Any() && lastWriteTimes.First() > File.GetLastWriteTime(configFilePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error occurred while checking folder changes: {ex.Message}");
                return false;
            }
        }

        private void PromptFolderSelection()
        {
            lblStatus.Text = "Please select a folder to index.";
        }

        private void SaveCurrentFolderPath(string folderPath)
        {
            try
            {
                File.WriteAllText(configFilePath, folderPath);
                currentFolderPath = folderPath;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error occurred while saving settings: {ex.Message}");
            }
        }

        private void InitializeContextMenu()
        {
            contextMenuStrip = new ContextMenuStrip();
            var openMenuItem = new ToolStripMenuItem("Open");
            openMenuItem.Click += OpenMenuItem_Click;
            var openFolderMenuItem = new ToolStripMenuItem("Open Path");
            openFolderMenuItem.Click += OpenFolderMenuItem_Click;
            contextMenuStrip.Items.Add(openMenuItem);
            contextMenuStrip.Items.Add(openFolderMenuItem);
            listResults.ContextMenuStrip = contextMenuStrip;
        }

        private void TxtSearch_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                btnSearch.PerformClick();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void OpenMenuItem_Click(object? sender, EventArgs e)
        {
            OpenSelectedEmail();
        }

        private void OpenFolderMenuItem_Click(object? sender, EventArgs e)
        {
            OpenSelectedEmailFolder();
        }

        private void OpenSelectedEmail()
        {
            if (listResults.SelectedItem != null)
            {
                string? subject = listResults.SelectedItem.ToString();
                if (subject != null && emailCache.ContainsKey(subject))
                {
                    try
                    {
                        string? filePath = emailCache[subject];
                        if (!string.IsNullOrEmpty(filePath))
                        {
                            ProcessStartInfo psi = new ProcessStartInfo
                            {
                                FileName = filePath,
                                UseShellExecute = true
                            };
                            Process.Start(psi);
                        }
                    }
                    catch (System.Exception ex)
                    {
                        MessageBox.Show($"Unable to open the file: {ex.Message}");
                    }
                }
            }
        }

        private void OpenSelectedEmailFolder()
        {
            if (listResults.SelectedItem != null)
            {
                string? subject = listResults.SelectedItem.ToString();
                if (subject != null && emailCache.ContainsKey(subject))
                {
                    try
                    {
                        string? filePath = emailCache[subject];
                        if (!string.IsNullOrEmpty(filePath))
                        {
                            string? folderPath = Path.GetDirectoryName(filePath);
                            if (!string.IsNullOrEmpty(folderPath))
                            {
                                ProcessStartInfo psi = new ProcessStartInfo
                                {
                                    FileName = "explorer.exe",
                                    Arguments = $"/select,\"{filePath}\"",
                                    UseShellExecute = true
                                };
                                Process.Start(psi);
                            }
                        }
                    }
                    catch (System.Exception ex)
                    {
                        MessageBox.Show($"Unable to open the folder: {ex.Message}");
                    }
                }
            }
        }

        private void btnSelectFolder_Click(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Please select a folder containing emails to be indexed.";
                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    string selectedPath = dialog.SelectedPath;

                    if (currentFolderPath.Equals(selectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        MessageBox.Show("The selected folder has already been indexed.", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    if (System.IO.Directory.Exists(indexPath))
                    {
                        try
                        {
                            System.IO.Directory.Delete(indexPath, true);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show($"Error occurred while deleting the existing index: {ex.Message}");
                            return;
                        }
                    }

                    IndexEmails(selectedPath);
                }
            }
        }

        private void IndexEmails(string rootFolderPath)
        {
            try
            {
                btnSelectFolder.Enabled = false;
                btnCheckChanges.Enabled = false;
                btnSearch.Enabled = false;
                progressBar.Value = 0;
                lblStatus.Text = "Preparing index...";
                System.Windows.Forms.Application.DoEvents();

                System.IO.Directory.CreateDirectory(indexPath);
                LoadFolderStructure(rootFolderPath);

                var analyzer = new StandardAnalyzer(AppLuceneVersion);
                using var dir = FSDirectory.Open(new DirectoryInfo(indexPath));

                var config = new IndexWriterConfig(AppLuceneVersion, analyzer)
                {
                    OpenMode = OpenMode.CREATE
                };

                using var writer = new IndexWriter(dir, config);

                int totalFiles = CountMsgFiles(rootFolderPath);
                progressBar.Maximum = totalFiles;
                lblStatus.Text = $"Total of {totalFiles} files found. Starting indexing...";
                System.Windows.Forms.Application.DoEvents();

                ProcessDirectory(rootFolderPath, writer, 0);
                writer.Commit();

                SaveCurrentFolderPath(rootFolderPath);

                lblStatus.Text = "Indexing is complete.";
                progressBar.Value = progressBar.Maximum;
                btnSearch.Enabled = true;
                btnCheckChanges.Enabled = true;
                MessageBox.Show("Email indexing is complete.");
            }
            catch (System.Exception ex)
            {
                lblStatus.Text = "Error occurred during indexing";
                MessageBox.Show($"Error occurred during email indexing: {ex.Message}");
            }
            finally
            {
                btnSelectFolder.Enabled = true;
                btnCheckChanges.Enabled = true;
            }
        }

        private int CountMsgFiles(string path)
        {
            try
            {
                int count = System.IO.Directory.GetFiles(path, "*.msg", SearchOption.AllDirectories).Length;
                return count;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error occurred while counting the number of files: {ex.Message}");
                return 0;
            }
        }

        private int ProcessDirectory(string directoryPath, IndexWriter writer, int currentCount)
        {
            foreach (string file in System.IO.Directory.GetFiles(directoryPath, "*.msg"))
            {
                IndexMsgFile(file, writer);
                currentCount++;
                progressBar.Value = currentCount;
                lblStatus.Text = $"Processing: {currentCount} completed";
                System.Windows.Forms.Application.DoEvents();
            }

            foreach (string dir in System.IO.Directory.GetDirectories(directoryPath))
            {
                currentCount = ProcessDirectory(dir, writer, currentCount);
            }

            return currentCount;
        }

        private void IndexMsgFile(string filePath, IndexWriter writer)
        {
            try
            {
                var app = new OutlookApp();
                var msg = app.Session.OpenSharedItem(filePath) as OutlookMailItem;

                if (msg != null)
                {
                    string fileName = Path.GetFileName(filePath);

                    var doc = new Document();
                    doc.Add(new StringField("path", filePath, Field.Store.YES));
                    doc.Add(new TextField("subject", fileName, Field.Store.YES));
                    doc.Add(new TextField("body", msg.Body ?? "", Field.Store.YES));
                    doc.Add(new TextField("sender", msg.SenderName ?? "", Field.Store.YES));

                    writer.AddDocument(doc);

                    System.Runtime.InteropServices.Marshal.ReleaseComObject(msg);
                }
                System.Runtime.InteropServices.Marshal.ReleaseComObject(app);
            }
            catch (System.Exception ex)
            {
                lblStatus.Text = $"Error occurred while processing the file: {filePath}";
                Debug.WriteLine($"Error processing file {filePath}: {ex.Message}");
            }
        }

        private void btnSearch_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtSearch.Text))
            {
                MessageBox.Show("Enter a keyword to search.");
                return;
            }

            try
            {
                var analyzer = new StandardAnalyzer(AppLuceneVersion);
                using var dir = FSDirectory.Open(new DirectoryInfo(indexPath));
                using var reader = DirectoryReader.Open(dir);
                var searcher = new IndexSearcher(reader);

                var parser = new MultiFieldQueryParser(AppLuceneVersion,
                    new[] { "subject", "body", "sender" },
                    analyzer);

                var query = parser.Parse(txtSearch.Text.Trim());
                var hits = searcher.Search(query, 1000).ScoreDocs;

                listResults.Items.Clear();
                emailCache.Clear();

                foreach (var hit in hits)
                {
                    var doc = searcher.Doc(hit.Doc);
                    string? path = doc.Get("path");
                    string? subject = doc.Get("subject");

                    // 선택된 폴더에 속한 결과만 표시
                    if (subject != null && path != null)
                    {
                        string? directory = Path.GetDirectoryName(path);
                        if (selectedFolders.Count == 0 ||
                            (directory != null && selectedFolders.Any(f => directory.StartsWith(f, StringComparison.OrdinalIgnoreCase))))
                        {
                            emailCache[subject] = path;
                            listResults.Items.Add(subject);
                        }
                    }
                }

                lblStatus.Text = $"Search results: {listResults.Items.Count} items found";
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"Error occurred during the search: {ex.Message}");
            }
        }

        private void listResults_DoubleClick(object sender, EventArgs e)
        {
            OpenSelectedEmail();
        }

        private void btnCheckChanges_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(currentFolderPath) || !System.IO.Directory.Exists(currentFolderPath))
            {
                MessageBox.Show("No indexed folder available or the folder is invalid. Please select a folder first.",
                                "Notification",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                return;
            }

            if (HasFolderChanged(currentFolderPath))
            {
                lblStatus.Text = "Folder changes detected. Updating index...";
                IndexEmails(currentFolderPath);
            }
            else
            {
                lblStatus.Text = "No changes detected. Ready to search.";
                MessageBox.Show("No changes were detected.", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
