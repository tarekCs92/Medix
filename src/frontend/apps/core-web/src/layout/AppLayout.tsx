import { useState } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router';
import { Avatar, Button, Dropdown, Flex, Layout, Menu, Typography, type MenuProps } from 'antd';
import {
  AppstoreOutlined,
  BarChartOutlined,
  HomeOutlined,
  InboxOutlined,
  LogoutOutlined,
  MedicineBoxOutlined,
  ShoppingCartOutlined,
  ShoppingOutlined,
  TeamOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { colors } from '@medix/ui';
import { useAuth } from '../auth/AuthContext';

// Modules arrive sprint by sprint (docs/ROADMAP.md); disabled items mark what's coming.
const menuItems: MenuProps['items'] = [
  { key: '/', icon: <HomeOutlined />, label: 'الرئيسية' },
  { key: 'pos', icon: <ShoppingCartOutlined />, label: 'نقطة البيع', disabled: true },
  { key: 'catalog', icon: <MedicineBoxOutlined />, label: 'الأصناف', disabled: true },
  { key: 'purchasing', icon: <ShoppingOutlined />, label: 'المشتريات', disabled: true },
  { key: 'inventory', icon: <InboxOutlined />, label: 'المخزون', disabled: true },
  { key: 'customers', icon: <TeamOutlined />, label: 'العملاء', disabled: true },
  { key: 'reports', icon: <BarChartOutlined />, label: 'التقارير', disabled: true },
  { key: 'settings', icon: <AppstoreOutlined />, label: 'الإعدادات', disabled: true },
];

export function AppLayout() {
  const { user, signOut } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [collapsed, setCollapsed] = useState(false);

  const userMenu: MenuProps['items'] = [
    { key: 'logout', icon: <LogoutOutlined />, label: 'تسجيل الخروج', onClick: signOut },
  ];

  return (
    <Layout style={{ minHeight: '100%' }}>
      <Layout.Sider collapsible collapsed={collapsed} onCollapse={setCollapsed} width={232}>
        <Flex justify="center" style={{ padding: '20px 12px' }}>
          <img
            src={collapsed ? '/favicon.svg' : '/logo-core-on-dark.svg'}
            alt="Medix Core"
            style={{ height: collapsed ? 32 : 36, maxWidth: '100%' }}
          />
        </Flex>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={[location.pathname]}
          items={menuItems}
          onClick={({ key }) => key.startsWith('/') && navigate(key)}
        />
      </Layout.Sider>

      <Layout>
        <Layout.Header
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            paddingInline: 24,
            borderBottom: `1px solid ${colors.mint}`,
          }}
        >
          <Typography.Text strong>{user?.tenantName}</Typography.Text>
          <Dropdown menu={{ items: userMenu }} trigger={['click']}>
            <Button type="text">
              <Flex align="center" gap={8}>
                <Avatar size="small" icon={<UserOutlined />} style={{ background: colors.primary }} />
                {user?.fullName}
              </Flex>
            </Button>
          </Dropdown>
        </Layout.Header>

        <Layout.Content style={{ padding: 24 }}>
          <Outlet />
        </Layout.Content>
      </Layout>
    </Layout>
  );
}
