using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class CreateGameCubeBanner : OwnerFocusForm
    {
        public CreateGameCubeBanner()
        {
            InitializeComponent();
        }
        
        /// <summary>
        /// Create a new CreateGameCubeBanner form with the specified banner filepath.
        /// </summary>
        /// <param name="banner">The filepath to the GameCube Banner (.bnr)</param>
        public CreateGameCubeBanner(string banner) : this()
        {
            UpdateFieldsFromBanner(banner);
        }

        private void SetBannerImage(Image newImage)
        {
            var previousImage = bannerPictureBox.Image;
            if (ReferenceEquals(previousImage, newImage))
                return;
            bannerPictureBox.Image = newImage;
            previousImage?.Dispose();
        }

        private void cancelButton_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void saveButton_Click(object sender, EventArgs e)
        {
            Image sourceImage = bannerPictureBox.Image;
            if (sourceImage == null)
            {
                MessageBox.Show("Please select an image before saving the banner.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Get save location from dialog
            using SaveFileDialog dialog = new SaveFileDialog
            {
                Filter = "GameCube Banner (*.bnr)|*.bnr",
                Title = "Save GameCube Banner",
                FileName = GameCubeBanner.DEFAULT_FILENAME,
                AddExtension = true,
                DefaultExt = "bnr"
            };

            if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
            {
                using Bitmap image = GameCubeBannerDialogHelper.RenderBannerBitmap(sourceImage);

                GameCubeBanner banner = new GameCubeBanner(
                    image,
                    titleTextBox.Text,
                    creatorTextBox.Text,
                    titleFullTextBox.Text,
                    creatorFullTextBox.Text,
                    descriptionTextBox.Text);

                // Save banner to file
                if (banner.SaveToFile(dialog.FileName))
                {
                    MessageBox.Show("Banner saved successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show("Failed to save banner.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void selectImageButton_Click(object sender, EventArgs e)
        {
            // Open file dialog to select image
            using OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Image Files|*.bmp;*.jpg;*.jpeg;*.png;*.gif;*.tif;*.tiff",
                Title = "Select an image file"
            };
            
            if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
            {
                // Update PictureBox with image
                try
                {
                    using var fileImage = Image.FromFile(dialog.FileName);
                    SetBannerImage(new Bitmap(fileImage));
                    imagePathTextBox.Text = dialog.FileName;
                    metadataTextChanged(null, null);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Failed to load image: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void UpdateFieldsFromBanner(string filepath)
        {
            // Import banner from file
            GameCubeBanner banner;
            try
            {
                banner = GameCubeBanner.ImportFromFile(filepath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                MessageBox.Show($"Failed to import banner: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (banner != null)
            {
                // Set metadata fields
                titleTextBox.Text = banner.Title;
                creatorTextBox.Text = banner.Creator;
                titleFullTextBox.Text = banner.TitleFull;
                creatorFullTextBox.Text = banner.CreatorFull;
                descriptionTextBox.Text = banner.Description;

                // Convert image to PictureBox
                SetBannerImage(banner.Image);

                // Update image path text box
                imagePathTextBox.Text = filepath;
            }
            else
            {
                MessageBox.Show("Failed to import banner.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        
        private void metadataTextChanged(object sender, EventArgs e)
        {
            // Enable save button if all metadata fields are filled
            saveButton.Enabled = GameCubeBannerDialogHelper.CanSaveMetadata(
                titleTextBox.Text,
                creatorTextBox.Text,
                titleFullTextBox.Text,
                creatorFullTextBox.Text,
                descriptionTextBox.Text);
        }

        private void importBnrButton_Click(object sender, EventArgs e)
        {
            // Open file dialog to select BNR file
            
            using OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "GameCube Banner (*.bnr)|*.bnr",
                Title = "Select a GameCube Banner file"
            };
            
            if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
            {
                UpdateFieldsFromBanner(dialog.FileName);
            }
        }

        private void CreateGameCubeBanner_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true &&
                GameCubeBannerDialogHelper.TryExtractFirstFileDrop(e.Data.GetData(DataFormats.FileDrop) as string[], out string filePath) &&
                GameCubeBannerDialogHelper.ClassifyDroppedFile(filePath) != BannerDropKind.None)
            {
                e.Effect = DragDropEffects.Copy;
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }

        private void CreateGameCubeBanner_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true &&
                GameCubeBannerDialogHelper.TryExtractFirstFileDrop(e.Data.GetData(DataFormats.FileDrop) as string[], out string filePath))
            {
                try
                {
                    switch (GameCubeBannerDialogHelper.ClassifyDroppedFile(filePath))
                    {
                        case BannerDropKind.Image:
                            using (var image = System.Drawing.Image.FromFile(filePath))
                                SetBannerImage(new Bitmap(image));
                            imagePathTextBox.Text = filePath;
                            break;
                        case BannerDropKind.Banner:
                            UpdateFieldsFromBanner(filePath);
                            break;
                        default:
                            MessageBox.Show("Unsupported file type. Must be a supported image or GameCube Banner file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error: " + ex.Message);
                }
            }
        }
    }
}